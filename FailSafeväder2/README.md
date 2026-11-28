# Inlämningsuppgift 2 - WeatherMonitor

Mitt projekt för inlämningsuppgift 2. Det är en konsolapplikation byggd i .NET/C# som läser in väderdata från både en JSON-fil och ett externt API, sparar informationen i en SQL-databas med Entity Framework Core och presenterar statistik i konsolen.

### Hur programmet fungerar
* **Filimport:** Läser in `weather_data.json` (totalt 200 rader). Koden tvättar decimaler och felaktiga format. 191 rader godkänns och sparas i databasen, medan de 9 trasiga raderna fångas upp och skrivs till `bad_data.log`.
* **API-anrop:** Hämtar aktuell mätdata (temperatur och luftfuktighet) för Göteborg från Open-Meteo API och sparar i databasen. Anropet ligger i try-catch för att hantera eventuella nätverksfel.
* **Visa data & statistik:** Med Spectre.Console kan man välja mätstation och se alla sparade mätpunkter, eller få fram medel-, max- och mintemperatur via LINQ.
* **Dubbletter:** Programmet kontrollerar stationsnamn och tidsstämpel innan sparning så att samma mätning inte läggs till två gånger.

### Databas
* Körs lokalt mot `(localdb)\MSSQLLocalDB`.
* Skapad med EF Core Code First. Migrationsfiler ligger i mappen `/Migrations`.
* Connection string ligger i `appsettings.json`.