using System.Globalization;
using System.Resources;
using System.Windows.Markup;

namespace PrintToSvg;

public sealed class LocalizeExtension(string key) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => UI.Text(key);
}

internal static class UI
{
    private static readonly ResourceManager Resources = new("PrintToSvg.Strings", typeof(UI).Assembly);

    public static string Text(string key, params object[] args)
    {
        var format = Resources.GetString(key, CultureInfo.CurrentUICulture)
            ?? throw new MissingManifestResourceException(key);
        return args.Length == 0 ? format : string.Format(CultureInfo.CurrentCulture, format, args);
    }
}
