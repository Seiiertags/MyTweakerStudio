using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WinTweakStudio.Views.Workshop;

public partial class WorkshopMiniAppsTab : UserControl
{
    internal WorkshopView? Host { get; set; }

    public WorkshopMiniAppsTab()
    {
        InitializeComponent();
    }

    private void OnBrowseMiniAppExe(object sender, RoutedEventArgs e) => Host?.OnBrowseMiniAppExe(sender, e);
    private void OnSaveMiniApp(object sender, RoutedEventArgs e) => Host?.OnSaveMiniApp(sender, e);
    private void OnRefreshMiniAppConsole(object sender, RoutedEventArgs e) => Host?.OnRefreshMiniAppConsole(sender, e);
    private void OnCloseMiniAppConsole(object sender, RoutedEventArgs e) => Host?.OnCloseMiniAppConsole(sender, e);
}
