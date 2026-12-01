using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BatteryDisplay;

public sealed partial class DashboardShell : UserControl
{
    public DashboardShell() => InitializeComponent();

    internal event Action<string>? DestinationInvoked;

    internal void SetWorkspace(UIElement workspace) => Navigation.Content = workspace;

    internal void SelectDestination(string destination)
    {
        var items = Navigation.MenuItems.Concat(Navigation.FooterMenuItems).OfType<NavigationViewItem>();
        Navigation.SelectedItem = items.FirstOrDefault(item => Equals(item.Tag, destination));
    }

    private void OnItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer?.Tag is string destination) DestinationInvoked?.Invoke(destination);
    }
}
