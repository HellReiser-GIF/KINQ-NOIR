using System.Text;
using ZapretManager.Models;
using ZapretManager.Services;

// Offline packaging fixture only. This executable neither launches the engine nor touches
// the network. The package script invokes it solely for the freshly extracted QA bundle.
if (args.Length != 2 || args[0] is not ("generate" or "verify" or "migrate")) throw new ArgumentException("Expected generate|verify|migrate and the fixture directory.");
var root = Path.GetFullPath(args[1]);
const string catalogStart = "KINQ NOIR verified domain compatibility pack:";
ZapretInstallation Load() => new()
{
    RootPath = root,
    BinPath = Path.Combine(root, "bin"),
    ListsPath = Path.Combine(root, "lists"),
    UtilsPath = Path.Combine(root, "utils"),
    ServiceBatPath = Path.Combine(root, "service.bat"),
    Version = File.ReadLines(Path.Combine(root, "service.bat"))
        .Any(x => x.Contains("2.0.0", StringComparison.Ordinal)) ? "2.0.0" : throw new InvalidDataException("Expected Flowseal 2.0.0"),
    Engine = new(Path.Combine(root, "bin", "winws2.exe"), Path.Combine(root, "lua"), true, true),
    Profiles = Directory.EnumerateFiles(root, "*.bat").Where(x => !Path.GetFileName(x).StartsWith("service", StringComparison.OrdinalIgnoreCase))
        .Select(x => new ConfigProfile(Path.GetFileNameWithoutExtension(x), x)).ToArray()
};
var installation = Load();
KinqSplitProfileBuilder.VerifyEngine(installation);
var stock = installation.Profiles.Where(p => !KinqSplitProfileBuilder.IsGenerated(p.FileName)).ToArray();
if (stock.Length != 24 || stock.Any(p => !KinqSplitVerifiedRelease.Profiles.ContainsKey(p.FileName)))
    throw new InvalidDataException("Original 24 profiles missing or changed");
var pack = KinqSplitProfileBuilder.BuildPack(stock, KinqSplitProfileBuilder.DefaultAllow, KinqSplitProfileBuilder.DefaultExclude);
if (pack.Skipped.Count > 0) throw new InvalidDataException("Pinned profiles could not be reduced: " + string.Join(", ", pack.Skipped));
if (pack.Profiles.Count != 48 || pack.EquivalentVariants != 0)
    throw new InvalidDataException("Unexpected unique compatibility pack size");
if (args[0] is "generate" or "migrate")
{
    KinqSplitProfileBuilder.InstallDefaultPack(installation);
    installation = Load();
}
var generated = installation.Profiles.Where(p => KinqSplitProfileBuilder.IsGenerated(p.FileName)).ToArray();
if (!generated.Select(p => p.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(pack.Profiles.Select(p => p.ProfileId)))
    throw new InvalidDataException("Generated profile catalog differs from verified builder");
foreach (var profile in generated)
    KinqSplitProfileBuilder.ValidateGeneratedForUse(installation, profile);
var tcp = pack.Profiles.Count(output => Encoding.UTF8.GetString(output.Batch).Contains("rem KINQ Split transport: TCP\r\n", StringComparison.Ordinal));
if (tcp == 0 || tcp == pack.Profiles.Count) throw new InvalidDataException("Both transport scopes required");
foreach (var output in pack.Profiles)
{
    var text = Encoding.UTF8.GetString(output.Batch);
    if (text.Contains("rem KINQ Split transport: TCP\r\n", StringComparison.Ordinal) &&
        (text.Contains("--wf-udp-out", StringComparison.Ordinal) || text.Contains("--filter-udp", StringComparison.Ordinal)))
        throw new InvalidDataException("TCP-only variant modified UDP");
}
var catalog = catalogStart + Environment.NewLine +
    $"{stock.Length} original, {pack.Profiles.Count} unique additional ({pack.Profiles.Count - tcp} TCP+QUIC, {tcp} TCP), {pack.EquivalentVariants} equivalent commands omitted." + Environment.NewLine +
    string.Join(Environment.NewLine, generated.Select(p => p.FileName + "  " + KinqSplitProfileBuilder.Describe(p)).OrderBy(x => x, StringComparer.Ordinal)) + Environment.NewLine;
if (args[0] == "generate") File.WriteAllText(Path.Combine(root, "COMPATIBILITY-CATALOG.txt"), catalog, new UTF8Encoding(false));
else if (args[0] == "verify" && File.ReadAllText(Path.Combine(root, "COMPATIBILITY-CATALOG.txt")).Replace("\r\n","\n") != catalog.Replace("\r\n","\n"))
    throw new InvalidDataException("Compatibility catalog metadata differs");
Console.WriteLine($"{stock.Length} original + {pack.Profiles.Count} unique additional profiles; equivalent={pack.EquivalentVariants}; TCP={tcp}; total={stock.Length + pack.Profiles.Count}");