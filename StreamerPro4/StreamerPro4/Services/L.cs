using System.Windows;

namespace StreamerPro4.Services;

/// <summary>Textos de la interfaz (Strings/es.xaml y en.xaml). En XAML se usan con {DynamicResource s.clave}.</summary>
public static class L
{
    static ResourceDictionary? _current;

    public static string Language { get; private set; } = "es";

    public static void Apply(string language)
    {
        language = language == "en" ? "en" : "es";
        var dict = new ResourceDictionary { Source = new Uri($"pack://application:,,,/Strings/{language}.xaml") };
        var merged = Application.Current.Resources.MergedDictionaries;
        if (_current != null) merged.Remove(_current);
        merged.Add(dict);
        _current = dict;
        Language = language;
    }

    public static string T(string key) =>
        Application.Current?.TryFindResource(key) as string ?? key;

    public static string F(string key, params object[] args) => string.Format(T(key), args);
}
