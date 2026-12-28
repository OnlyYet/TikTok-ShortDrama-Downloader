using System.Windows;
using ShortDramaCN.Services;

namespace ShortDramaCN;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        LocalizationService.Apply(null);
        base.OnStartup(e);
    }
}
