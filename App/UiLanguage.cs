using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;
using MyDyIsland.Core;

namespace MyDyIsland;

/// <summary>Seçilen dili uygular ve XAML'deki metinlere haber verir; dil değişince programı yeniden başlatmak gerekmez.</summary>
internal sealed class UiLanguage : INotifyPropertyChanged
{
    public static UiLanguage Current { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsEnglish => Texts.IsEnglish;

    /// <param name="choice">"tr", "en" ya da Windows'un dilini izlemek için null.</param>
    public void Use(string? choice)
    {
        Texts.IsEnglish = (choice ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) != "tr";
        PropertyChanged?.Invoke(this, new(nameof(IsEnglish)));
    }
}

/// <summary>XAML'de iki dilli metin: Text="{local:T 'Ayarlar', 'Settings'}".</summary>
public sealed class TExtension(string turkish, string english) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new Binding(nameof(UiLanguage.IsEnglish)) { Source = UiLanguage.Current, Mode = BindingMode.OneWay, Converter = new Pick(turkish, english) }
            .ProvideValue(serviceProvider);

    private sealed class Pick(string turkish, string english) : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is true ? english : turkish;
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }
}
