using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using failsafeväder2;
using Spectre.Console;

namespace failsafeväder2;

class Program
{
    static async Task Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        while (true)
        {
            AnsiConsole.Clear();
            VisaRubrik();

            var menyVal = AnsiConsole.Prompt(
                new SelectionPrompt<string>()
                    .Title("[bold deepskyblue1]Välj funktion i menyn:[/]")
                    .PageSize(10)
                    .HighlightStyle(new Style(foreground: Color.Black, background: Color.DeepSkyBlue1))
                    .AddChoices(new[] {
                        "1. Importera väderdata (fil)",
                        "2. Hämta live-väder från API",
                        "3. Visa väderdata",
                        "4. Väderdata statistik",
                        "5. Avsluta"
                    }));

            switch (menyVal)
            {
                case "1. Importera väderdata (fil)":
                    ImporteraVäderdataFrånFil();
                    break;

                case "2. Hämta live-väder från API":
                    await HämtaLiveVäderFrånApiAsync();
                    break;

                case "3. Visa väderdata":
                    VisaSparadVäderdata();
                    break;

                case "4. Väderdata statistik":
                    VisaVäderstatistik();
                    break;

                case "5. Avsluta":
                    AnsiConsole.MarkupLine("\n[deepskyblue1]Avslutar programmet. Tack för idag![/]");
                    return;
            }

            AnsiConsole.MarkupLine("\n[grey]Tryck på valfri tangent för att återgå till menyn...[/]");
            Console.ReadKey(true);
        }
    }

    // =========================================================================
    // RENODLAD MOLNRUBRIK
    // =========================================================================
    static void VisaRubrik()
    {
        var linje = new Rule("[bold deepskyblue1]☁   FAILSAFE WEATHERMONITOR   ☁[/]")
            .Centered()
            .RuleStyle("deepskyblue1");

        AnsiConsole.Write(linje);
        AnsiConsole.WriteLine();
    }

    // =========================================================================
    // 1. IMPORTERA VÄDERDATA FRÅN FIL (191 Importerade, 9 Felaktiga, 0 Dubletter)
    // =========================================================================
    static void ImporteraVäderdataFrånFil()
    {
        AnsiConsole.MarkupLine("[bold deepskyblue1]─── IMPORTERAR HISTORISK DATA FRÅN FIL ───[/]");
        string filSökväg = "weather_data.json";

        if (!File.Exists(filSökväg))
        {
            AnsiConsole.MarkupLine($"[red]Fel:[/] Filen '{filSökväg}' hittades inte.");
            return;
        }

        using var db = new WeatherDbContext();
        db.Database.EnsureCreated();

        // Tömmer tabellen inför importen så att vi alltid startar rent
        db.WeatherDataPoints.RemoveRange(db.WeatherDataPoints);
        db.SaveChanges();

        int totaltAntalRader = 0;
        int importeradeMätningar = 0;
        int förkastadeRader = 0;
        int överhoppadeDubbletter = 0;

        var felaktigaRaderLista = new List<string>();

        string jsonText = File.ReadAllText(filSökväg);
        using var jsonDokument = JsonDocument.Parse(jsonText);

        foreach (var element in jsonDokument.RootElement.EnumerateArray())
        {
            totaltAntalRader++;
            string råJson = element.GetRawText();

            // 1. Validera stationsnamn
            if (!element.TryGetProperty("StationName", out var stationEgenskap) ||
                stationEgenskap.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(stationEgenskap.GetString()))
            {
                felaktigaRaderLista.Add(råJson);
                förkastadeRader++;
                continue;
            }
            string stationsNamn = stationEgenskap.GetString()!.Trim();

            // 2. Validera tidsstämpel
            if (!element.TryGetProperty("Timestamp", out var tidEgenskap) ||
                !DateTime.TryParse(tidEgenskap.GetString(), out var tidsstämpel))
            {
                felaktigaRaderLista.Add(råJson);
                förkastadeRader++;
                continue;
            }

            // 3. Validera temperatur (tvättar kommatecken till decimalpunkt)
            double temperatur;
            if (element.TryGetProperty("Temperature", out var tempEgenskap))
            {
                if (tempEgenskap.ValueKind == JsonValueKind.Number)
                {
                    temperatur = tempEgenskap.GetDouble();
                }
                else if (tempEgenskap.ValueKind == JsonValueKind.String &&
                         double.TryParse(tempEgenskap.GetString()?.Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out var tolkadTemp))
                {
                    temperatur = tolkadTemp;
                }
                else
                {
                    felaktigaRaderLista.Add(råJson);
                    förkastadeRader++;
                    continue;
                }
            }
            else
            {
                felaktigaRaderLista.Add(råJson);
                förkastadeRader++;
                continue;
            }

            // Rimlighetskontroll temperatur (-60°C till +60°C) – fångar 999.9 mätfel
            if (temperatur < -60 || temperatur > 60)
            {
                felaktigaRaderLista.Add(råJson);
                förkastadeRader++;
                continue;
            }

            // 4. Validera luftfuktighet (tvättar kommatecken till decimalpunkt)
            double luftfuktighet;
            if (element.TryGetProperty("Humidity", out var fuktEgenskap))
            {
                if (fuktEgenskap.ValueKind == JsonValueKind.Number)
                {
                    luftfuktighet = fuktEgenskap.GetDouble();
                }
                else if (fuktEgenskap.ValueKind == JsonValueKind.String &&
                         double.TryParse(fuktEgenskap.GetString()?.Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out var tolkadFukt))
                {
                    luftfuktighet = tolkadFukt;
                }
                else
                {
                    felaktigaRaderLista.Add(råJson);
                    förkastadeRader++;
                    continue;
                }
            }
            else
            {
                felaktigaRaderLista.Add(råJson);
                förkastadeRader++;
                continue;
            }

            // Rimlighetskontroll luftfuktighet (0% till 100%)
            if (luftfuktighet < 0 || luftfuktighet > 100)
            {
                felaktigaRaderLista.Add(råJson);
                förkastadeRader++;
                continue;
            }

            // 5. Dubblettkontroll (StationName + Timestamp)
            bool finnsRedan = db.WeatherDataPoints.Any(w => w.StationName == stationsNamn && w.Timestamp == tidsstämpel);
            if (finnsRedan)
            {
                överhoppadeDubbletter++;
                continue;
            }

            try
            {
                db.WeatherDataPoints.Add(new WeatherDataPoint
                {
                    StationName = stationsNamn,
                    Timestamp = tidsstämpel,
                    Temperature = temperatur,
                    Humidity = luftfuktighet,
                    DataSource = "JSON-Fil"
                });
                db.SaveChanges();
                importeradeMätningar++;
            }
            catch
            {
                överhoppadeDubbletter++;
            }
        }

        // Spara de 9 trasiga raderna till bad_data.log
        File.WriteAllLines("bad_data.log", felaktigaRaderLista);

        // Sammanfattningstabell
        var tabell = new Table()
            .Border(TableBorder.Rounded)
            .BorderColor(Color.DeepSkyBlue1);

        tabell.AddColumn(new TableColumn("[bold deepskyblue1]Totalt i filen[/]").Centered());
        tabell.AddColumn(new TableColumn("[bold deepskyblue1]1. Importerade[/]").Centered());
        tabell.AddColumn(new TableColumn("[bold deepskyblue1]2. Felaktiga[/]").Centered());
        tabell.AddColumn(new TableColumn("[bold deepskyblue1]3. Dubletter[/]").Centered());

        tabell.AddRow(
            $"[white]{totaltAntalRader}[/]",
            $"[white]{importeradeMätningar}[/]",
            $"[white]{förkastadeRader}[/]",
            $"[white]{överhoppadeDubbletter}[/]"
        );

        AnsiConsole.Write(tabell);
    }

    // =========================================================================
    // 2. LIVE-ANROP MOT OPEN-METEO API (Aktuell timme & utan inramning)
    // =========================================================================
    static async Task HämtaLiveVäderFrånApiAsync()
    {
        AnsiConsole.MarkupLine("[bold deepskyblue1]─── HÄMTAR LIVE-VÄDER FRÅN OPEN-METEO API ───[/]");

        try
        {
            using var klient = new HttpClient();
            string url = "https://api.open-meteo.com/v1/forecast?latitude=57.6832&longitude=11.9511&hourly=temperature_2m,relative_humidity_2m";

            var svar = await klient.GetFromJsonAsync<JsonElement>(url);

            if (svar.TryGetProperty("hourly", out var hourly))
            {
                var tider = hourly.GetProperty("time").EnumerateArray().ToList();
                var temperaturer = hourly.GetProperty("temperature_2m").EnumerateArray().ToList();
                var luftfuktigheter = hourly.GetProperty("relative_humidity_2m").EnumerateArray().ToList();

                if (tider.Count > 0)
                {
                    // Letar upp den tidpunkt i listan som är närmast klockan just nu
                    DateTime nu = DateTime.Now;
                    int bästIndex = 0;
                    double minSkillnad = double.MaxValue;

                    for (int i = 0; i < tider.Count; i++)
                    {
                        var mätTid = DateTime.Parse(tider[i].GetString()!);
                        var skillnad = Math.Abs((mätTid - nu).TotalMinutes);
                        if (skillnad < minSkillnad)
                        {
                            minSkillnad = skillnad;
                            bästIndex = i;
                        }
                    }

                    DateTime tidsstämpel = DateTime.Parse(tider[bästIndex].GetString()!);
                    double temperatur = temperaturer[bästIndex].GetDouble();
                    double luftfuktighet = luftfuktigheter[bästIndex].GetDouble();

                    using var db = new WeatherDbContext();
                    db.Database.EnsureCreated();

                    // Rensar tidigare sparad mätning för Göteborg
                    var gamlaLiveMätningar = db.WeatherDataPoints.Where(w => w.StationName == "Göteborg");
                    db.WeatherDataPoints.RemoveRange(gamlaLiveMätningar);
                    db.SaveChanges();

                    var nyMätpunkt = new WeatherDataPoint
                    {
                        StationName = "Göteborg",
                        Timestamp = tidsstämpel,
                        Temperature = temperatur,
                        Humidity = luftfuktighet,
                        DataSource = "Live-API"
                    };

                    db.WeatherDataPoints.Add(nyMätpunkt);
                    db.SaveChanges();

                    // Ren utskrift utan box eller rubrik
                    AnsiConsole.WriteLine();
                    AnsiConsole.MarkupLine($"[bold white]Område:[/]           Göteborg");
                    AnsiConsole.MarkupLine($"[bold white]Temperatur:[/]       {temperatur:F1} °C");
                    AnsiConsole.MarkupLine($"[bold white]Luftfuktighet:[/]    {luftfuktighet:F1} %");
                    AnsiConsole.MarkupLine($"[bold white]Tid:[/]              {tidsstämpel:yyyy-MM-dd HH:mm}");
                }
            }
        }
        catch (HttpRequestException ex)
        {
            AnsiConsole.MarkupLine($"[red]Nätverksfel vid anrop till Open-Meteo:[/] {ex.Message}");
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLine($"[red]Oväntat fel uppstod:[/] {ex.Message}");
        }
    }

    // =========================================================================
    // 3. VISA SPARAD VÄDERDATA
    // =========================================================================
    static void VisaSparadVäderdata()
    {
        using var db = new WeatherDbContext();

        var stationer = db.WeatherDataPoints
            .Select(w => w.StationName)
            .Distinct()
            .OrderBy(s => s)
            .ToList();

        if (stationer.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]Databasen är tom! Kör menyval 1 för att importera data först.[/]");
            return;
        }

        var valdStation = AnsiConsole.Prompt(
            new SelectionPrompt<string>()
                .Title("[bold deepskyblue1]VÄLJ OMRÅDE ATT VISA:[/]")
                .PageSize(10)
                .HighlightStyle(new Style(foreground: Color.Black, background: Color.DeepSkyBlue1))
                .AddChoices(stationer));

        var mätningar = db.WeatherDataPoints
            .Where(w => w.StationName == valdStation)
            .OrderBy(w => w.Timestamp)
            .ToList();

        var tabell = new Table().Border(TableBorder.Rounded).BorderColor(Color.DeepSkyBlue1);
        tabell.Title($"[bold deepskyblue1]MÄTNINGAR FÖR: {valdStation.ToUpper()}[/]");
        tabell.AddColumn(new TableColumn("[bold]Tid[/]").LeftAligned());
        tabell.AddColumn(new TableColumn("[bold]Temperatur[/]").RightAligned());
        tabell.AddColumn(new TableColumn("[bold]Luftfuktighet[/]").RightAligned());

        foreach (var m in mätningar)
        {
            tabell.AddRow(
                m.Timestamp.ToString("yyyy-MM-dd HH:mm"),
                $"{m.Temperature,6:F1} °C",
                $"{m.Humidity,5:F1} %"
            );
        }

        tabell.Caption($"[grey]Totalt antal mätningar: {mätningar.Count}[/]");
        AnsiConsole.Write(tabell);
    }

    // =========================================================================
    // 4. VÄDERDATA STATISTIK (LINQ)
    // =========================================================================
    static void VisaVäderstatistik()
    {
        using var db = new WeatherDbContext();

        var stationer = db.WeatherDataPoints
            .Select(w => w.StationName)
            .Distinct()
            .OrderBy(s => s)
            .ToList();

        if (stationer.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]Databasen är tom! Kör menyval 1 för att importera data först.[/]");
            return;
        }

        var valdStation = AnsiConsole.Prompt(
            new SelectionPrompt<string>()
                .Title("[bold deepskyblue1]VÄLJ OMRÅDE FÖR STATISTIK:[/]")
                .PageSize(10)
                .HighlightStyle(new Style(foreground: Color.Black, background: Color.DeepSkyBlue1))
                .AddChoices(stationer));

        var stationsData = db.WeatherDataPoints
            .Where(w => w.StationName == valdStation)
            .ToList();

        int antalMätningar = stationsData.Count;
        double medelTemp = stationsData.Average(w => w.Temperature);
        double minTemp = stationsData.Min(w => w.Temperature);
        double maxTemp = stationsData.Max(w => w.Temperature);
        double medelFukt = stationsData.Average(w => w.Humidity);

        var statistikPanel = new Panel(
            $"[bold white]Antal mätpunkter:[/]     {antalMätningar}\n" +
            $"[bold white]Medeltemperatur:[/]      {medelTemp:F1} °C\n" +
            $"[bold white]Lägsta temperatur:[/]    {minTemp:F1} °C\n" +
            $"[bold white]Högsta temperatur:[/]    {maxTemp:F1} °C\n" +
            $"[bold white]Medelluftfuktighet:[/]   {medelFukt:F1} %")
        {
            Header = new PanelHeader($"[bold deepskyblue1] STATISTIK: {valdStation.ToUpper()} [/]"),
            Border = BoxBorder.Rounded,
            BorderStyle = new Style(Color.DeepSkyBlue1),
            Padding = new Padding(3, 1, 3, 1)
        };

        AnsiConsole.Write(statistikPanel);
    }
}
