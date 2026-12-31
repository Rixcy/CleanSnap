using System.Windows.Controls;
using CleanSnap.Models;

namespace CleanSnap.Windows;

public partial class PreviewOptions : System.Windows.Controls.UserControl
{
    public PreviewOptions() => InitializeComponent();

    public void LoadFrom(AppSettings settings)
    {
        switch (AppSettings.NormalizeCorner(settings.OverlayCorner))
        {
            case "TopLeft": TopLeft.IsChecked = true; break;
            case "TopRight": TopRight.IsChecked = true; break;
            case "BottomRight": BottomRight.IsChecked = true; break;
            default: BottomLeft.IsChecked = true; break;
        }
        Dismiss.SelectedIndex = settings.AutoDismissSeconds switch { 15 => 1, 30 => 2, 60 => 3, _ => 0 };
    }

    public void ApplyTo(AppSettings settings)
    {
        settings.OverlayCorner = TopLeft.IsChecked == true ? "TopLeft" :
            TopRight.IsChecked == true ? "TopRight" : BottomRight.IsChecked == true ? "BottomRight" : "BottomLeft";
        settings.AutoDismissSeconds = int.Parse((string)((ComboBoxItem)Dismiss.SelectedItem).Tag);
    }
}
