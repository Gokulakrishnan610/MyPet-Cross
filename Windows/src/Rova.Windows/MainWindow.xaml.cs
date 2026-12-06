using System.Diagnostics;
using System.IO;
using System.Speech.Synthesis;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Rova.Core;
using Rova.Core.Agent;
using QRCoder;

namespace Rova.Windows;

public partial class MainWindow : Window
{
    private readonly UserSettings _settings = UserSettings.Load();
    private readonly RuntimeSettings _runtimeSettings = new();
    private readonly OllamaRuntime _runtime;
    private readonly ModelManager _models;
    private readonly LinkHost _host;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private SpeechSynthesizer? _speech;
    private CancellationTokenSource? _chat;
    private bool _loading = true;
    private bool _capturing;
    private readonly WindowsPlatform _platform;
    private readonly LocalModels _local;
    private readonly TaskRunner _runner;
    private readonly DispatcherTimer _scheduler = new() { Interval = TimeSpan.FromSeconds(15) };
    private string? _attachment;
    private McpPresets.Preset? _pendingPreset;

    public MainWindow()
    {
        InitializeComponent();
        _runtimeSettings.TrySet(_settings.OllamaUrl);
        _runtime = new OllamaRuntime(_runtimeSettings);
        _models = new ModelManager(_runtime);
        _host = new LinkHost
        {
            ComputerName = Environment.MachineName,
            Models = _models,
            Chat = (prompt, onText, cancel) => ChatWith(prompt, onText, cancel),
            Automate = async (prompt, onText, cancel) =>
            {
                var lines = new List<string>();
                var events = new AgentEvents { Step = s => Dispatcher.Invoke(() => { if (s.State != StepState.Running) { lines.Add($"{(s.State == StepState.Done ? "✓" : "✕")} {s.Title}"); onText(string.Join("\n", lines)); } }) };
                var result = await _runner.RunAsync(prompt, await ModelsAsync(), LongMemory.Digest(), events, cancel: cancel);
                onText(string.Join("\n", lines.Append("").Append(result.Text)));
            },
            Search = async (query, cancel) => (await _runner.RunAsync("look up " + query, await ModelsAsync(), "", new AgentEvents(), cancel: cancel)).Text,
        };
        _platform = new WindowsPlatform(this);
        _local = new LocalModels(_runtime);
        _runner = new TaskRunner(_platform, _local);
        ApplyAgentSettings();
        _scheduler.Tick += async (_, _) => await RunDueJobsAsync();
        _scheduler.Start();
        SourceInitialized += (_, _) => RegisterHotkeys();
        _host.Changed += () => Dispatcher.BeginInvoke(RefreshConnect);
        _models.Changed += () => Dispatcher.BeginInvoke(RefreshModels);
        _timer.Tick += async (_, _) => await CaptureIfWatched();
        _timer.Start();
        ServerUrl.Text = _settings.OllamaUrl;
        CreativitySlider.Value = _settings.Creativity;
        CreativityLabel.Text = $"Creativity {_settings.Creativity:0.00}";
        ReadAloudBox.IsChecked = _settings.ReadAloud;
        _loading = false;
        RefreshConnect();
        RefreshModels();
        Loaded += async (_, _) => { await _models.RefreshAsync(); RefreshAgent(); await FirstRunAsync(); };
        Closed += (_, _) => { McpHub.StopAll(); _host.Dispose(); _runtime.Dispose(); _speech?.Dispose(); };
        if (RunState.Load() is { } unfinished)
            Transcript.AppendText($"Rova: Your last task stopped after {unfinished.Finished.Count} of {unfinished.Steps.Count} steps: “{unfinished.Prompt}”. Say “resume” to finish it.\n\n");
    }

    private Task ChatWith(string prompt, Action<string> onText, CancellationToken cancel) =>
        OllamaChat.StreamAsync(_runtime, _settings.PrimaryModel,
            "You are Rova, a concise local personal assistant. Reply in English by default. Never claim you performed external actions.",
            prompt, _settings.Creativity, onText, cancel);

    // ---- Connect ----
    private async void ShareButton_Click(object sender, RoutedEventArgs e)
    {
        if (_host.Sharing) { _host.Stop(); ShareScreen.IsChecked = false; }
        else await _host.StartAsync();
        RefreshConnect();
    }

    private void RefreshConnect()
    {
        ShareStatus.Text = _host.Status;
        ShareButton.Content = _host.Sharing ? "Stop Sharing" : "Start Sharing";
        SharePanel.Visibility = _host.Sharing && _host.PairingCode.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_host.Sharing && _host.PairingCode.Length > 0)
        {
            CodeText.Text = "Code: " + _host.PairingCode;
            using var generator = new QRCodeGenerator();
            using var data = generator.CreateQrCode(_host.PairingLink, QRCodeGenerator.ECCLevel.M);
            var png = new PngByteQRCode(data).GetGraphic(8);
            var image = new BitmapImage();
            image.BeginInit(); image.StreamSource = new MemoryStream(png); image.CacheOption = BitmapCacheOption.OnLoad; image.EndInit();
            QrImage.Source = image;
        }
        TaskList.Items.Clear();
        foreach (var job in _host.Jobs.Reverse())
        {
            var state = job.State == JobState.AwaitingApproval ? "awaiting approval" : job.State.ToString().ToLowerInvariant();
            TaskList.Items.Add($"[{job.Action}] {job.Prompt}  —  {state}");
        }
    }

    private void CopyCode_Click(object sender, RoutedEventArgs e) { if (_host.PairingCode.Length > 0) Clipboard.SetText(_host.PairingCode); }
    private void ClearFinished_Click(object sender, RoutedEventArgs e) => _host.ClearFinished();
    private void ShareScreen_Changed(object sender, RoutedEventArgs e) { if (ShareScreen.IsChecked != true) _host.Snapshot = null; }

    private async Task CaptureIfWatched()
    {
        if (_capturing || !_host.Sharing || ShareScreen.IsChecked != true) return;
        if (DateTime.UtcNow - _host.LastSnapshotRequest > TimeSpan.FromSeconds(6) && _host.Snapshot is not null) return;
        _capturing = true;
        try { _host.Snapshot = await Task.Run(ScreenCapture.CapturePrimary); }
        finally { _capturing = false; }
    }

    // ---- Chat ----
    private void Prompt_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; Send_Click(sender, e); }
    }

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        var text = Prompt.Text.Trim();
        if (_attachment is not null && text.Length == 0) text = "Summarise the key points.";
        if (text.Length == 0 || _chat is not null) return;
        var attachment = _attachment;
        _attachment = null;
        Prompt.Clear();
        Transcript.AppendText($"You: {text}{(attachment is null ? "" : $"  [{Path.GetFileName(attachment)}]")}\n");
        SendButton.IsEnabled = false; StopButton.IsEnabled = true;
        _chat = new CancellationTokenSource();
        try
        {
            string reply;
            if (attachment is not null)
            {
                ChatStatus.Text = "  Reading the document…";
                reply = await DocumentQA.AnswerAsync(text, attachment, (await ModelsAsync()).Chat, _local, _chat.Token);
            }
            else
            {
                var events = new AgentEvents
                {
                    Status = status => Dispatcher.Invoke(() => ChatStatus.Text = "  " + status),
                    Step = step => Dispatcher.Invoke(() =>
                    {
                        if (step.State == StepState.Running) return;
                        Transcript.AppendText($"   {(step.State == StepState.Done ? "✓" : "✕")} {step.Title}\n");
                        Transcript.ScrollToEnd();
                    }),
                };
                var outcome = await _runner.RunAsync(text, await ModelsAsync(), LongMemory.Digest(), events, cancel: _chat.Token);
                reply = outcome.Text + (outcome.Sources.Count == 0 ? "" : "\nSources:\n" + string.Join("\n", outcome.Sources.Select(src => $"  {src.Title} — {src.Url}")));
            }
            Transcript.AppendText($"Rova: {reply}\n\n");
            if (_settings.ReadAloud) Speak(reply);
        }
        catch (OperationCanceledException) { Transcript.AppendText("Rova: Stopped.\n\n"); }
        catch (Exception ex) { Transcript.AppendText($"Rova: Couldn’t finish that. {ex.Message}\n\n"); }
        Transcript.ScrollToEnd();
        _chat.Dispose(); _chat = null;
        SendButton.IsEnabled = true; StopButton.IsEnabled = false; ChatStatus.Text = "";
        RefreshAgent();
    }

    private void StopChat_Click(object sender, RoutedEventArgs e) => _chat?.Cancel();
    private void ClearChat_Click(object sender, RoutedEventArgs e) => Transcript.Clear();

    private void Speak(string text)
    {
        try { _speech ??= new SpeechSynthesizer(); _speech.SpeakAsyncCancelAll(); _speech.SpeakAsync(text); } catch { }
    }

    // ---- Models ----
    private sealed class ModelRow
    {
        public string Name { get; init; } = "";
        public string Detail { get; init; } = "";
        public string FitText { get; init; } = "";
        public Brush FitBrush { get; init; } = Brushes.Gray;
        public double Percent { get; init; }
        public Visibility ProgressVisibility { get; init; } = Visibility.Collapsed;
        public string ActionText { get; init; } = "";
        public Visibility ActionVisibility { get; init; } = Visibility.Visible;
        public Visibility ForgetVisibility { get; init; } = Visibility.Collapsed;
    }

    private static string Size(long bytes) => bytes >= 1_000_000_000 ? $"{bytes / 1e9:0.0} GB" : $"{bytes / 1_000_000} MB";

    private void RefreshModels()
    {
        var rows = new List<ModelRow>();
        foreach (var m in _models.Entries)
        {
            string detail = m.Error is not null ? m.Error
                : m.Busy is not null ? m.Busy + (m.Progress is { } p ? $" · {(int)(p * 100)}%" : "")
                : m.Installed ? $"{m.Role} · Downloaded · {Size(m.Bytes)}"
                : $"{m.Role} · Not downloaded" + (m.Bytes > 0 ? $" · {Size(m.Bytes)}" : "");
            if (m.Installed && !string.IsNullOrEmpty(m.Details)) detail += "\n" + m.Details;
            var fitBrush = m.Fit switch { "Fits comfortably" => Brushes.LightGreen, "Tight on this computer" => Brushes.Orange, "May not fit" => Brushes.IndianRed, _ => Brushes.Gray };
            rows.Add(new ModelRow
            {
                Name = m.Name, Detail = detail, FitText = m.Fit is null ? "" : m.Fit + (m.FitNote is null ? "" : " — " + m.FitNote), FitBrush = fitBrush,
                Percent = (m.Progress ?? 0) * 100, ProgressVisibility = m.Progress is null ? Visibility.Collapsed : Visibility.Visible,
                ActionText = m.Progress is not null ? "Cancel" : m.Installed ? "Delete" : "Download",
                ActionVisibility = m.Busy is not null && m.Progress is null ? Visibility.Collapsed : Visibility.Visible,
                ForgetVisibility = m.Custom == true && !m.Installed ? Visibility.Visible : Visibility.Collapsed,
            });
        }
        ModelList.ItemsSource = rows;
        var info = _models.Info;
        RuntimeText.Text = (info.Running ? $"Runtime running · Ollama {info.Version}" : "Runtime not running")
            + (info.ModelsPath.Length > 0 ? $"\nFolder: {info.ModelsPath}\n{_models.Entries.Count(x => x.Installed)} downloaded · {Size(info.ModelsBytes)} used" + (info.FreeBytes > 0 ? $" · {Size(info.FreeBytes)} free" : "") : "")
            + (_models.Notice.Length > 0 ? "\n" + _models.Notice : "");
        var installed = _models.Entries.Where(x => x.Installed && x.BuiltIn != true).Select(x => x.Name).ToList();
        if (!installed.SequenceEqual(PrimaryBox.Items.Cast<string>()))
        {
            _loading = true;
            PrimaryBox.ItemsSource = installed;
            PrimaryBox.SelectedItem = installed.Contains(_settings.PrimaryModel) ? _settings.PrimaryModel : null;
            _loading = false;
        }
    }

    private async void ModelAction_Click(object sender, RoutedEventArgs e)
    {
        var name = (string)((Button)sender).Tag;
        var entry = _models.Entries.First(x => x.Name == name);
        if (entry.Progress is not null) _models.CancelDownload(name);
        else if (entry.Installed)
        {
            if (MessageBox.Show($"Delete {name} from this computer? You can download it again later.", "Rova", MessageBoxButton.OKCancel) == MessageBoxResult.OK)
                AddStatus.Text = _models.Delete(name) ?? "";
        }
        else AddStatus.Text = _models.Download(name) ?? "";
        await Task.CompletedTask;
    }

    private void ModelForget_Click(object sender, RoutedEventArgs e) => _models.RemoveFromList((string)((Button)sender).Tag);

    private async void AddModel_Click(object sender, RoutedEventArgs e)
    {
        AddStatus.Text = "Checking Ollama's library…";
        AddStatus.Text = await _models.AddAndDownloadAsync(NewModel.Text) ?? "";
        if (AddStatus.Text.Length == 0) NewModel.Clear();
    }

    private async void SaveServer_Click(object sender, RoutedEventArgs e)
    {
        if (!_runtimeSettings.TrySet(ServerUrl.Text)) { ServerStatus.Text = "Enter an address like http://192.168.1.20:11434 or https://ollama.example.com."; return; }
        _settings.OllamaUrl = _runtimeSettings.IsManaged ? "" : _runtimeSettings.Base;
        ServerUrl.Text = _settings.OllamaUrl;
        _settings.Save();
        ServerStatus.Text = "Checking…";
        await _models.RefreshAsync();
        ServerStatus.Text = _models.Notice.Length > 0 ? _models.Notice : _runtimeSettings.IsManaged ? "Using Rova's own local server." : $"Connected to {_runtimeSettings.Base}.";
    }

    private void DefaultServer_Click(object sender, RoutedEventArgs e) { ServerUrl.Text = ""; SaveServer_Click(sender, e); }
    private void Link_Navigate(object sender, RequestNavigateEventArgs e) { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); e.Handled = true; }

    // ---- Settings ----
    private void PrimaryBox_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || PrimaryBox.SelectedItem is not string name) return;
        _settings.PrimaryModel = name; _settings.Save();
    }

    private void Creativity_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        _settings.Creativity = e.NewValue; CreativityLabel.Text = $"Creativity {e.NewValue:0.00}"; _settings.Save();
    }

    private void ReadAloud_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings.ReadAloud = ReadAloudBox.IsChecked == true; _settings.Save();
    }

    // ---- Agent ----
    private async Task<TaskRunner.Models> ModelsAsync()
    {
        var installed = await _local.InstalledAsync();
        return TaskRunner.Resolve(installed, _settings.PrimaryModel, _settings.AgentModel, _settings.CodingModel, _settings.RetryModel, _settings.FastModel);
    }

    private void ApplyAgentSettings()
    {
        AgentSettings.City = _settings.City;
        AgentSettings.NewsTopics = _settings.NewsTopics;
        AgentSettings.ProjectFolder = _settings.ProjectFolder;
        AgentSettings.CleanupDays = Math.Max(1, _settings.CleanupDays);
        AgentSettings.CopyResults = _settings.CopyResults;
        AgentSettings.FastModel = _settings.FastModel;
    }

    private sealed record McpRow(string Id, string Title, string Note, string Action);

    private async void RefreshAgent()
    {
        _loading = true;
        var installed = (await _local.InstalledAsync()).Order().ToList();
        void Fill(ComboBox box, string chosen)
        {
            var items = new List<string> { "Automatic" };
            items.AddRange(installed);
            box.ItemsSource = items;
            box.SelectedItem = chosen.Length > 0 && installed.Contains(chosen) ? chosen : "Automatic";
        }
        Fill(AgentBox, _settings.AgentModel); Fill(CodingBox, _settings.CodingModel); Fill(RetryBox, _settings.RetryModel);
        var models = TaskRunner.Resolve(installed.ToHashSet(), _settings.PrimaryModel, _settings.AgentModel, _settings.CodingModel, _settings.RetryModel, _settings.FastModel);
        ModelSummary.Text = $"Using {models.Agent} for planning, {models.Coding} for code" + (models.Retry is null ? "" : $", {models.Retry} if a reply is declined") + (models.Fast is null ? "." : $", {models.Fast} for short questions.");
        FastBox.IsChecked = _settings.FastModel;
        BriefingBox.IsChecked = _settings.BriefingDaily; BriefingTimeBox.Text = _settings.BriefingTime;
        CityBox.Text = _settings.City; TopicsBox.Text = _settings.NewsTopics; CopyBackBox.IsChecked = _settings.CopyResults;
        ProjectText.Text = _settings.ProjectFolder.Length == 0 ? "No project folder" : _settings.ProjectFolder;
        CleanupBox.Text = _settings.CleanupDays.ToString();
        JobList.ItemsSource = Schedules.Load().Select(j => $"{j.Id} · {j.Kind} · {j.Next:g}{(j.Every is null ? "" : " · " + j.Label)} · {j.Text}").ToList();
        var servers = McpPresets.All.Select(p => new McpRow(p.Id, p.Title, p.Note, McpHub.Servers().ContainsKey(p.Id) ? "Remove" : "Add")).ToList();
        McpList.ItemsSource = servers;
        _loading = false;
    }

    private void ModelChoice_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        string Pick(ComboBox box) => box.SelectedItem is string s && s != "Automatic" ? s : "";
        _settings.AgentModel = Pick(AgentBox); _settings.CodingModel = Pick(CodingBox); _settings.RetryModel = Pick(RetryBox);
        _settings.Save();
        RefreshAgent();
    }

    private void Everyday_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings.FastModel = FastBox.IsChecked == true;
        _settings.City = CityBox.Text.Trim(); _settings.NewsTopics = TopicsBox.Text.Trim();
        _settings.CopyResults = CopyBackBox.IsChecked == true;
        if (int.TryParse(CleanupBox.Text, out var days) && days > 0) _settings.CleanupDays = days;
        var time = BriefingTimeBox.Text.Trim();
        var briefing = BriefingBox.IsChecked == true;
        Schedules.Remove(Briefing.JobText);
        if (briefing)
        {
            try { Schedules.Add(Schedules.JobKind.task, Briefing.JobText, "every day at " + time); EverydayStatus.Text = $"Briefing scheduled every day at {time}."; }
            catch (Exception ex) { EverydayStatus.Text = ex.Message; briefing = false; }
        }
        _settings.BriefingDaily = briefing; _settings.BriefingTime = time;
        _settings.Save();
        ApplyAgentSettings();
    }

    private void AllowControl_Changed(object sender, RoutedEventArgs e) => _host.AllowControl = AllowControl.IsChecked == true;

    private void Attach_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Documents|*.pdf;*.docx;*.txt;*.md;*.csv;*.json;*.html|All files|*.*" };
        if (dialog.ShowDialog(this) == true) { _attachment = dialog.FileName; ChatStatus.Text = $"  Attached {Path.GetFileName(_attachment)} — ask a question about it."; }
    }

    private void ChooseProject_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog();
        if (dialog.ShowDialog(this) == true) { _settings.ProjectFolder = dialog.FolderName; _settings.Save(); ApplyAgentSettings(); RefreshAgent(); }
    }

    private void ClearProject_Click(object sender, RoutedEventArgs e) { _settings.ProjectFolder = ""; _settings.Save(); ApplyAgentSettings(); RefreshAgent(); }

    private void RemoveJob_Click(object sender, RoutedEventArgs e)
    {
        if (JobList.SelectedItem is string row) { Schedules.Remove(row.Split(' ')[0]); RefreshAgent(); }
    }

    private static void OpenFolder(string path) { Directory.CreateDirectory(path); Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
    private void OpenMemory_Click(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(LongMemory.FactsFile)) { Directory.CreateDirectory(AgentHome.Folder); File.WriteAllText(LongMemory.FactsFile, "# What Rova remembers\n"); }
        Process.Start(new ProcessStartInfo(LongMemory.FactsFile) { UseShellExecute = true });
    }
    private void OpenSkills_Click(object sender, RoutedEventArgs e)
    {
        if (UserSkills.All().Count == 0)
        {
            var folder = AgentHome.Ensure(Path.Combine(UserSkills.Folder, "daily-standup"));
            File.WriteAllText(Path.Combine(folder, "SKILL.md"), "---\nname: daily-standup\ndescription: Write my daily standup from today's git commits\n---\n1. Use the project folder (project_info).\n2. Run: git log --since=yesterday --oneline\n3. Write three short lines: Yesterday, Today, Blockers.\n");
        }
        OpenFolder(UserSkills.Folder);
    }

    private void McpAction_Click(object sender, RoutedEventArgs e)
    {
        var preset = McpPresets.All.First(p => p.Id == (string)((Button)sender).Tag);
        if (McpHub.Servers().ContainsKey(preset.Id)) { McpPresets.Remove(preset.Id); McpStatus.Text = $"Removed {preset.Title}."; RefreshAgent(); return; }
        if (preset.SecretKey is null) { McpPresets.Add(preset, null); McpStatus.Text = $"Added {preset.Title}."; RefreshAgent(); return; }
        _pendingPreset = preset;
        McpSecretPanel.Visibility = Visibility.Visible;
        McpStatus.Text = $"Paste your {preset.SecretLabel}, then Save. It is kept only in Rova's mcp.json on this computer.";
    }

    private void McpSecret_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingPreset is null || McpSecret.Password.Length == 0) return;
        McpPresets.Add(_pendingPreset, McpSecret.Password);
        McpSecret.Clear(); McpSecretPanel.Visibility = Visibility.Collapsed;
        McpStatus.Text = $"Added {_pendingPreset.Title}. Ask Rova to use it, for example “use github to list my open pull requests”.";
        _pendingPreset = null;
        RefreshAgent();
    }

    private void BriefingNow_Click(object sender, RoutedEventArgs e) { Tabs.SelectedIndex = 1; Prompt.Text = "morning briefing"; Send_Click(sender, e); }
    private void WeeklyNow_Click(object sender, RoutedEventArgs e) { Tabs.SelectedIndex = 1; Prompt.Text = "weekly summary"; Send_Click(sender, e); }

    /// <summary>Reminders notify at once; requests run when Rova is free; watches check and alert.</summary>
    private async Task RunDueJobsAsync()
    {
        foreach (var job in Schedules.TakeDue())
        {
            switch (job.Kind)
            {
                case Schedules.JobKind.remind:
                    _platform.Notify("Rova reminder", job.Text);
                    Transcript.AppendText($"Rova: ⏰ Reminder: {job.Text}\n\n");
                    break;
                case Schedules.JobKind.task when job.Text == Briefing.JobText:
                    var briefing = await Briefing.MakeAsync();
                    Transcript.AppendText($"Rova: {briefing}\n\n");
                    _platform.Notify("Rova briefing", "Your morning briefing is ready.");
                    break;
                case Schedules.JobKind.task:
                    if (_chat is null) { Tabs.SelectedIndex = 1; Prompt.Text = job.Text; Send_Click(this, new RoutedEventArgs()); }
                    break;
                case Schedules.JobKind.watch when job.Watch is not null:
                    var (alert, value) = await Watchers.CheckAsync(job.Watch);
                    job.Watch.Last = value;
                    Schedules.Update(job);
                    if (alert is null) break;
                    _platform.Notify("Rova alert", alert);
                    Transcript.AppendText($"Rova: 👀 {alert}\n\n");
                    if (job.Watch.Below is not null) Schedules.Remove(job.Id);
                    break;
            }
        }
    }

    // ---- Global shortcuts: Ctrl+Alt+Space opens Rova, Ctrl+Alt+Shift+Space explains the front window ----
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);

    private void RegisterHotkeys()
    {
        var handle = new WindowInteropHelper(this).Handle;
        RegisterHotKey(handle, 1, 0x0001 | 0x0002 | 0x4000, 0x20);
        RegisterHotKey(handle, 2, 0x0001 | 0x0002 | 0x0004 | 0x4000, 0x20);
        HwndSource.FromHwnd(handle)?.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (msg != 0x0312) return IntPtr.Zero;
            handled = true;
            Show(); Activate(); Tabs.SelectedIndex = 1;
            if (wParam.ToInt32() == 2 && _chat is null) { Prompt.Text = "what's on my screen?"; Send_Click(this, new RoutedEventArgs()); }
            return IntPtr.Zero;
        });
    }

    /// <summary>First launch: recommend a model that fits this computer and offer to download it.</summary>
    private async Task FirstRunAsync()
    {
        if (_settings.Onboarded) return;
        _settings.Onboarded = true; _settings.Save();
        var memory = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1_073_741_824;
        var pick = memory >= 16 ? "qwen2.5:7b" : "qwen3:4b-instruct";
        var installed = await _local.InstalledAsync();
        if (installed.Contains(pick)) return;
        var answer = MessageBox.Show(this,
            $"Welcome to Rova.\n\nThis computer has about {memory} GB of memory. Rova recommends {pick} for planning and everyday tasks (it runs on this computer, nothing goes to the cloud).\n\nDownload it now? You can choose others in Models.",
            "Set up Rova", MessageBoxButton.YesNo, MessageBoxImage.Information);
        if (answer == MessageBoxResult.Yes) { Tabs.SelectedIndex = 4; AddStatus.Text = await _models.AddAndDownloadAsync(pick) ?? $"Downloading {pick}…"; }
    }
}
