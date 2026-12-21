using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WinTweakStudio.Views.Workshop;

public partial class WorkshopCreateTweakTab : UserControl
{
    internal WorkshopView? Host { get; set; }

    public WorkshopCreateTweakTab()
    {
        InitializeComponent();
    }

    private void OnCreateCustomTweak(object sender, RoutedEventArgs e) => Host?.OnCreateCustomTweak(sender, e);
}
