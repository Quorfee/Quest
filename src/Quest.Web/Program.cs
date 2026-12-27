using System.IO.Compression;
using System.Runtime.InteropServices.JavaScript;
using Avalonia;
using Avalonia.Browser;
using Quest.Web;

await JSHost.ImportAsync("quest", "../quest.js");
using (var packs = typeof(App).Assembly.GetManifestResourceStream("packs.zip")!)
{
    ZipFile.ExtractToDirectory(packs, App.PacksFolder);
}

await BrowserFiles.Load();
await AppBuilder.Configure<App>().StartBrowserAppAsync("out");
