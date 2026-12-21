using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WinTweakStudio.Views.Workshop;

public partial class WorkshopCreateModTab : UserControl
{
    internal WorkshopView? Host { get; set; }

    public WorkshopCreateModTab()
    {
        InitializeComponent();
    }

    private void OnBrowseCreateDll(object sender, RoutedEventArgs e) => Host?.OnBrowseCreateDll(sender, e);
    private void OnInsertCppTemplate(object sender, RoutedEventArgs e) => Host?.OnInsertCppTemplate(sender, e);
    private void OnCreateMod(object sender, RoutedEventArgs e) => Host?.OnCreateMod(sender, e);
    private void OnModKindChanged(object sender, RoutedEventArgs e) => Host?.OnModKindChanged(sender, e);
}
