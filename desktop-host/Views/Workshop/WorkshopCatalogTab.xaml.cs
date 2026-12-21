using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WinTweakStudio.Views.Workshop;

public partial class WorkshopCatalogTab : UserControl
{
    internal WorkshopView? Host { get; set; }

    public WorkshopCatalogTab()
    {
        InitializeComponent();
    }

    private void OnCloseModDetail(object sender, RoutedEventArgs e) => Host?.OnCloseModDetail(sender, e);
    private void OnCompileSelectedMod(object sender, RoutedEventArgs e) => Host?.OnCompileSelectedMod(sender, e);
    private void OnToggleSelectedMod(object sender, RoutedEventArgs e) => Host?.OnToggleSelectedMod(sender, e);
    private void OnExportSelectedMod(object sender, RoutedEventArgs e) => Host?.OnExportSelectedMod(sender, e);
    private void OnDetailSubTabDetails(object sender, RoutedEventArgs e) => Host?.OnDetailSubTabDetails(sender, e);
    private void OnDetailSubTabSettings(object sender, RoutedEventArgs e) => Host?.OnDetailSubTabSettings(sender, e);
    private void OnDetailSubTabSource(object sender, RoutedEventArgs e) => Host?.OnDetailSubTabSource(sender, e);
    private void OnDetailSubTabLogs(object sender, RoutedEventArgs e) => Host?.OnDetailSubTabLogs(sender, e);
    private void OnDetailSubTabAdvanced(object sender, RoutedEventArgs e) => Host?.OnDetailSubTabAdvanced(sender, e);
    private void OnSaveDetailSettings(object sender, RoutedEventArgs e) => Host?.OnSaveDetailSettings(sender, e);
    private void OnSaveDetailSource(object sender, RoutedEventArgs e) => Host?.OnSaveDetailSource(sender, e);
    private void OnRefreshDetailLogs(object sender, RoutedEventArgs e) => Host?.OnRefreshDetailLogs(sender, e);
    private void OnBrowseDetailDll(object sender, RoutedEventArgs e) => Host?.OnBrowseDetailDll(sender, e);
    private void OnSaveDetailAdvanced(object sender, RoutedEventArgs e) => Host?.OnSaveDetailAdvanced(sender, e);
    private void OnRefreshProcessesCombo(object sender, RoutedEventArgs e) => Host?.OnRefreshProcessesCombo(sender, e);
    private void OnAttachTargetPid(object sender, RoutedEventArgs e) => Host?.OnAttachTargetPid(sender, e);
    private void OnDetachTargetPid(object sender, RoutedEventArgs e) => Host?.OnDetachTargetPid(sender, e);
    private void OnModSearchChanged(object sender, TextChangedEventArgs e) => Host?.OnModSearchChanged(sender, e);
}
