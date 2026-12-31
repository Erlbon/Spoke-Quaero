using System;
using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using Roda.Common;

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
        var app = new Application();
        app.Resources.MergedDictionaries.Add(RodaSettings.Colours(RodaSettings.IsDark));
        RodaLanguage.Start(app.Resources);
        RodaErrors.Catch(app, "Quaero", RodaLanguage.Norwegian);
        var window = new MainWindow(args);
        WindowPlace.Remember(window, "Quaero");
        RodaAbout.AddTo(window, "Quaero", "quae·ro", "verb, Latin: I ask, I seek", "to ask; to look for. The word “query” comes from it.",
            "a program that opens CSV and Excel files and answers questions about them in SQL. It does not change the files you open. It also runs SQL on database servers: with “Allow changes” off only queries that read, but that check is not perfect. It goes online only for a server you connect to, or when your own SQL asks for something online.",
            null, RodaLanguage.Norwegian,
            ("Built with ", null), (".NET 10", "https://dotnet.microsoft.com/"), (", ", null), ("WPF", "https://github.com/dotnet/wpf"), (", ", null), ("DuckDB", "https://duckdb.org"), (", ", null), ("DuckDB.NET", "https://github.com/Giorgi/DuckDB.NET"),
            (", ", null), ("ClosedXML", "https://github.com/ClosedXML/ClosedXML"), (" and ", null), ("AvalonEdit", "https://github.com/icsharpcode/AvalonEdit"), (". The ODBC driver of a server is an extra download.", null));
        app.Run(window);
    }
}
