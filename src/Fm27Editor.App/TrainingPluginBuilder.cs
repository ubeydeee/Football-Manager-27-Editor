using System.Reflection;
using Fm27Editor.Core.Training;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Fm27Editor.App;

/// <summary>
/// Builds the in-game training plugin from its embedded source against the interop assemblies BepInEx generated for this
/// game build, and writes it to BepInEx/plugins. The interop assemblies are produced from the game, so the plugin cannot be
/// shipped prebuilt; compiling here also keeps it matched to whatever build the user runs.
/// </summary>
internal static class TrainingPluginBuilder
{
    // Not "*.cs.txt": MSBuild would read ".cs" as the Czech culture and move the file into a satellite assembly.
    const string Resource = "Fm27Editor.App.GamePlugin.AntrenmanPlugin.txt";

    public static string Source()
    {
        using var stream = typeof(TrainingPluginBuilder).Assembly.GetManifestResourceStream(Resource)
            ?? throw new InvalidOperationException("Eklenti kaynağı bulunamadı.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>Compiles and installs the plugin; returns a short report. Throws with the compiler messages when it fails.</summary>
    public static string Install(TrainingBridge bridge)
    {
        if (!bridge.HasBepInEx) throw new InvalidOperationException("BepInEx kurulu değil.");
        if (!bridge.HasInterop) throw new InvalidOperationException("BepInEx oyunun sınıflarını henüz dökmemiş: oyunu bir kez açıp ana menüye kadar bekle.");
        var references = new List<MetadataReference>();
        foreach (var dir in new[] { bridge.RuntimeDirectory, bridge.CoreDirectory, bridge.InteropDirectory })
        {
            if (!Directory.Exists(dir)) throw new InvalidOperationException($"Klasör yok: {dir}");
            foreach (var file in Directory.EnumerateFiles(dir, "*.dll"))
            {
                try
                {
                    // The folders also hold native DLLs (dobby, coreclr, msquic…); only managed assemblies can be references.
                    using (var pe = new System.Reflection.PortableExecutable.PEReader(File.OpenRead(file)))
                        if (!pe.HasMetadata) continue;
                    references.Add(MetadataReference.CreateFromFile(file));
                }
                catch (Exception ex) when (ex is IOException or BadImageFormatException or UnauthorizedAccessException) { }
            }
        }
        var tree = CSharpSyntaxTree.ParseText(Source(), new CSharpParseOptions(LanguageVersion.Latest));
        var compilation = CSharpCompilation.Create("FM27Editor.Antrenman", [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release, allowUnsafe: true)
                .WithSpecificDiagnosticOptions(new Dictionary<string, ReportDiagnostic> { ["CS1701"] = ReportDiagnostic.Suppress, ["CS1702"] = ReportDiagnostic.Suppress }));
        using var output = new MemoryStream();
        var result = compilation.Emit(output);
        if (!result.Success)
        {
            var errors = result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(8).Select(d => d.ToString());
            throw new InvalidOperationException("Eklenti derlenemedi:\n" + string.Join("\n", errors));
        }
        Directory.CreateDirectory(bridge.PluginsDirectory);
        File.WriteAllBytes(bridge.PluginPath, output.ToArray());
        string old = Path.Combine(bridge.PluginsDirectory, TrainingBridge.OldPluginFileName);
        string report = $"Eklenti kuruldu: {bridge.PluginPath}";
        if (File.Exists(old))
        {
            File.Move(old, old + ".kapali", overwrite: true);
            report += " (eski test eklentisi kapatıldı)";
        }
        return report;
    }
}
