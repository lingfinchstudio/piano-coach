using Microsoft.UI.Xaml.Markup;

namespace PianoCoach.App;

/// <summary>A chrome string in XAML: <c>Content="{local:L Key=TryAgain}"</c> (see <see cref="Strings"/>).</summary>
[MarkupExtensionReturnType(ReturnType = typeof(string))]
public sealed partial class L : MarkupExtension
{
    /// <summary>The key in <see cref="Strings"/>.</summary>
    public string Key { get; set; } = "";

    protected override object ProvideValue() => Strings.Get(Key);
}
