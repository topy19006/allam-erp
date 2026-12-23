using System.Windows;

namespace AllamSetup;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var code = Program.Run(e.Args);
        if (code != int.MinValue) { Shutdown(code); }
    }
}
