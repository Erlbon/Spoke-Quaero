using System;
using System.Globalization;
using System.Windows;
using System.Windows.Markup;

namespace Quaero;

public static class Program
{
    /// <summary>Quaero.exe [file.csv ...]: the files named open at once (Roda and "Open with" pass them this way).</summary>
    [STAThread]
    public static void Main(string[] args)
    {
        // WPF formats bound numbers and dates as en-US unless told the user's language (17.12.2026 and 0,5 in Norway)
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag)));
        new Application().Run(new MainWindow(args));
    }
}
