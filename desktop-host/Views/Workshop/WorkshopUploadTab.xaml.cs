using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WinTweakStudio.Views.Workshop;

public partial class WorkshopUploadTab : UserControl
{
    internal WorkshopView? Host { get; set; }

    public WorkshopUploadTab()
    {
        InitializeComponent();
    }

    private void OnUploadPickFile(object sender, RoutedEventArgs e) => Host?.OnUploadPickFile(sender, e);
    private void OnUploadConfirmSave(object sender, RoutedEventArgs e) => Host?.OnUploadConfirmSave(sender, e);
}
