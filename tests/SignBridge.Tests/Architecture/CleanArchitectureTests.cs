using System.Xml.Linq;
using SignBridge.Api;
using SignBridge.Core;
using SignBridge.ML;
using SignBridge.Nlp;
using SignBridge.Rigging3D;

namespace SignBridge.Tests.Architecture;

public sealed class CleanArchitectureTests
{
    [Fact]
    public void CoreAssembly_ShouldNotDependOnOuterLayersOrHeavyFrameworks()
    {
        var coreAssembly = typeof(CoreAssemblyMarker).Assembly;
        string[] referencedNames = coreAssembly.GetReferencedAssemblies()
            .Select(static a => a.Name ?? string.Empty)
            .ToArray();

        string[] forbiddenDependencies =
        [
            typeof(MLAssemblyMarker).Assembly.GetName().Name!,
            typeof(Rigging3DAssemblyMarker).Assembly.GetName().Name!,
            typeof(NlpAssemblyMarker).Assembly.GetName().Name!,
            typeof(ApiAssemblyMarker).Assembly.GetName().Name!,
            "SharpGLTF",
            "Microsoft.ML.OnnxRuntime",
            "Microsoft.EntityFrameworkCore",
            "Npgsql",
            "Microsoft.AspNetCore",
            "Microsoft.Extensions.AI",
        ];

        foreach (string forbidden in forbiddenDependencies)
        {
            referencedNames.Should().NotContain(
                name => name.StartsWith(forbidden, StringComparison.OrdinalIgnoreCase),
                because: $"SignBridge.Core must stay independent of {forbidden}");
        }
    }

    [Fact]
    public void ApplicationModules_ShouldNotDependOnApiOrEachOther()
    {
        string mlName = typeof(MLAssemblyMarker).Assembly.GetName().Name!;
        string riggingName = typeof(Rigging3DAssemblyMarker).Assembly.GetName().Name!;
        string nlpName = typeof(NlpAssemblyMarker).Assembly.GetName().Name!;
        string apiName = typeof(ApiAssemblyMarker).Assembly.GetName().Name!;

        string[] mlRefs = typeof(MLAssemblyMarker).Assembly.GetReferencedAssemblies().Select(static a => a.Name ?? string.Empty).ToArray();
        string[] riggingRefs = typeof(Rigging3DAssemblyMarker).Assembly.GetReferencedAssemblies().Select(static a => a.Name ?? string.Empty).ToArray();
        string[] nlpRefs = typeof(NlpAssemblyMarker).Assembly.GetReferencedAssemblies().Select(static a => a.Name ?? string.Empty).ToArray();

        mlRefs.Should().NotContain([riggingName, nlpName, apiName]);
        riggingRefs.Should().NotContain([mlName, nlpName, apiName]);
        nlpRefs.Should().NotContain([mlName, riggingName, apiName]);
    }

    [Fact]
    public void ProjectFiles_ShouldEnforceCleanArchitectureProjectReferences()
    {
        string repoRoot = FindRepoRoot();

        GetProjectReferences(Path.Combine(repoRoot, "src", "SignBridge.Core", "SignBridge.Core.csproj"))
            .Should().BeEmpty();

        GetProjectReferences(Path.Combine(repoRoot, "src", "SignBridge.ML", "SignBridge.ML.csproj"))
            .Should().Equal("SignBridge.Core.csproj");

        GetProjectReferences(Path.Combine(repoRoot, "src", "SignBridge.Rigging3D", "SignBridge.Rigging3D.csproj"))
            .Should().Equal("SignBridge.Core.csproj");

        GetProjectReferences(Path.Combine(repoRoot, "src", "SignBridge.Nlp", "SignBridge.Nlp.csproj"))
            .Should().Equal("SignBridge.Core.csproj");

        GetProjectReferences(Path.Combine(repoRoot, "src", "SignBridge.Api", "SignBridge.Api.csproj"))
            .Should().BeEquivalentTo(
                "SignBridge.Core.csproj",
                "SignBridge.ML.csproj",
                "SignBridge.Rigging3D.csproj",
                "SignBridge.Nlp.csproj");
    }

    private static string[] GetProjectReferences(string csprojPath)
    {
        var doc = XDocument.Load(csprojPath);
        return doc.Descendants("ProjectReference")
            .Select(static e => Path.GetFileName(((string?)e.Attribute("Include") ?? string.Empty).Replace('\\', '/')))
            .ToArray();
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "SignBridge.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate SignBridge.sln from test base directory.");
    }
}
