using Microsoft.Playwright;

namespace WarHub.Catalog.Cmon;

/// <summary>The same program with a browser one can see: <c>dotnet run --project src/Cmon -- acquire --source mfr-cmon</c>, about 13 minutes.</summary>
public static class Start
{
    public static async Task<int> Main(string[] args)
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = false });
        return Cli.Program.Start(args, new BrowserHandler(await browser.NewPageAsync()));
    }
}
