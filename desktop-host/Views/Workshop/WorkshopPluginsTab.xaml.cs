using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WinTweakStudio.Views.Workshop;

public partial class WorkshopPluginsTab : UserControl
{
    internal WorkshopView? Host { get; set; }

    public WorkshopPluginsTab()
    {
        InitializeComponent();
    }

    private void OnOpenMtpFileClick(object sender, RoutedEventArgs e) => Host?.OnOpenMtpFileClick(sender, e);
    private void OnRegisterMtpAssocClick(object sender, RoutedEventArgs e) => Host?.OnRegisterMtpAssocClick(sender, e);
    private void OnExportAuthorKeyClick(object sender, RoutedEventArgs e) => Host?.OnExportAuthorKeyClick(sender, e);
    private void OnImportAuthorKeyClick(object sender, RoutedEventArgs e) => Host?.OnImportAuthorKeyClick(sender, e);
    private void OnGenerateDevKeyClick(object sender, RoutedEventArgs e) => Host?.OnGenerateDevKeyClick(sender, e);
    private void OnDisableNotifStylerClick(object sender, RoutedEventArgs e) => Host?.OnDisableNotifStylerClick(sender, e);
    private void OnApplyNotifStylerClick(object sender, RoutedEventArgs e) => Host?.OnApplyNotifStylerClick(sender, e);
    private void OnBuildSignedMtpClick(object sender, RoutedEventArgs e) => Host?.OnBuildSignedMtpClick(sender, e);
    private void OnNotifAutostartChanged(object sender, RoutedEventArgs e) => Host?.OnNotifAutostartChanged(sender, e);
    private void OnNotifSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => Host?.OnNotifSliderChanged(sender, e);
}
