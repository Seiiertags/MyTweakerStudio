using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WinTweakStudio.Views.Workshop;

public partial class WorkshopAccountTab : UserControl
{
    internal WorkshopView? Host { get; set; }

    public WorkshopAccountTab()
    {
        InitializeComponent();
    }

    private void OnCreateOrLoginAccount(object sender, RoutedEventArgs e) => Host?.OnCreateOrLoginAccount(sender, e);
}
