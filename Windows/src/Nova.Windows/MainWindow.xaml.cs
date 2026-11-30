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
using Nova.Core;
using QRCoder;

namespace Nova.Windows;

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
            Automate = (_, _, _) => throw new LinkException("The Windows agent is not available yet."),
            Search = (_, _) => throw new LinkException("Web search is not available on Windows yet."),
        };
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
        Loaded += async (_, _) => await _models.RefreshAsync();
        Closed += (_, _) => { _host.Dispose(); _runtime.Dispose(); _speech?.Dispose(); };
    }

    private Task ChatWith(string prompt, Action<string> onText, CancellationToken cancel) =>
        OllamaChat.StreamAsync(_runtime, _settings.PrimaryModel,
            "You are NOVA, a concise local personal assistant. Reply in English by default. Never claim you performed external actions.",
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
        if (text.Length == 0 || _chat is not null) return;
        Prompt.Clear();
        Transcript.AppendText($"You: {text}\n");
        Transcript.AppendText("NOVA: ");
        SendButton.IsEnabled = false; StopButton.IsEnabled = true; ChatStatus.Text = $"  {_settings.PrimaryModel}…";
        _chat = new CancellationTokenSource();
        var reply = new StringBuilder();
        try
        {
            await ChatWith(text, chunk => Dispatcher.Invoke(() => { reply.Append(chunk); Transcript.AppendText(chunk); Transcript.ScrollToEnd(); }), _chat.Token);
            if (_settings.ReadAloud) Speak(reply.ToString());
        }
        catch (OperationCanceledException) { Transcript.AppendText(" [stopped]"); }
        catch (Exception ex) { Transcript.AppendText($"[{ex.Message}]"); }
        Transcript.AppendText("\n\n");
        _chat.Dispose(); _chat = null;
        SendButton.IsEnabled = true; StopButton.IsEnabled = false; ChatStatus.Text = "";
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
            if (MessageBox.Show($"Delete {name} from this computer? You can download it again later.", "NOVA", MessageBoxButton.OKCancel) == MessageBoxResult.OK)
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
        ServerStatus.Text = _models.Notice.Length > 0 ? _models.Notice : _runtimeSettings.IsManaged ? "Using NOVA's own local server." : $"Connected to {_runtimeSettings.Base}.";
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
}
