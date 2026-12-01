using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FrameCore.UI.Infrastructure;

namespace FrameCore.UI.Views;

public partial class GamesView : UserControl
{
    public GamesView()
    {
        InitializeComponent();
        // "Explore the 91 games": the list opens far below the fold, so the page glides down to it.
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is INotifyPropertyChanged old) old.PropertyChanged -= OnVmChanged;
            if (e.NewValue is INotifyPropertyChanged vm) vm.PropertyChanged += OnVmChanged;
        };
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != "ShowExplorer" || sender is not ViewModels.GamesViewModel { ShowExplorer: true } || !IsVisible) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => SmoothScroll.To(Explorer));
    }
}
