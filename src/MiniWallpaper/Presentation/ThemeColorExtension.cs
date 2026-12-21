using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;

namespace MiniWallpaper.Presentation;

internal sealed class Appearance : INotifyPropertyChanged
{
    internal static Appearance Current { get; } = new();
    public bool IsLight { get; private set; }
    public event PropertyChangedEventHandler? PropertyChanged;

    internal void Apply(AppearanceMode mode)
    {
        var light = mode == AppearanceMode.Light || (mode == AppearanceMode.System && WindowsUsesLightApps());
        if (light == IsLight)
            return;
        IsLight = light;
        PropertyChanged?.Invoke(this, new(nameof(IsLight)));
    }

    private static bool WindowsUsesLightApps()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is not 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }
}

// Bind the color, keeping the same shared brush for templates, open popups and chart drawings.
public sealed class ThemeColorExtension(string dark, string light) : MarkupExtension, IValueConverter
{
    private readonly Color darkColor = (Color)ColorConverter.ConvertFromString(dark);
    private readonly Color lightColor = (Color)ColorConverter.ConvertFromString(light);

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new Binding(nameof(Appearance.IsLight))
        {
            Source = Appearance.Current, Mode = BindingMode.OneWay, Converter = this,
        }.ProvideValue(serviceProvider);

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? lightColor : darkColor;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
