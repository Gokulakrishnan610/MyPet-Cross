using System.Windows;

namespace Rova.Windows;

public partial class App : Application
{
    public App() => Rova.Core.RenameMigration.Run();
}
