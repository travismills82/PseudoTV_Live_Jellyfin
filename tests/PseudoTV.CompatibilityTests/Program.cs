using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

if (args is not [var file, var version] || !Version.TryParse(version, out var expectedVersion))
{
    Console.Error.WriteLine("Usage: assembly-path four-part-version");
    return 2;
}

using var input = File.OpenRead(file);
using var pe = new PEReader(input);
var metadata = pe.GetMetadataReader();
var assembly = metadata.GetAssemblyDefinition();
Require(metadata.GetString(assembly.Name) == "Jellyfin.Plugin.PseudoTV" && assembly.Version == expectedVersion,
    "Plugin identity or version differs from the package.");

var attributes = new Dictionary<string, string?>();
foreach (var handle in assembly.GetCustomAttributes())
{
    var attribute = metadata.GetCustomAttribute(handle);
    if (attribute.Constructor.Kind != HandleKind.MemberReference)
    {
        continue;
    }

    var ctor = metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor);
    if (ctor.Parent.Kind != HandleKind.TypeReference)
    {
        continue;
    }

    var type = metadata.GetTypeReference((TypeReferenceHandle)ctor.Parent);
    var name = metadata.GetString(type.Name);
    if (name is "GuidAttribute" or "TargetFrameworkAttribute")
    {
        var reader = metadata.GetBlobReader(attribute.Value);
        Require(reader.ReadUInt16() == 1, "Invalid assembly attribute.");
        attributes.Add(name, reader.ReadSerializedString());
    }
}

Require(attributes.GetValueOrDefault("GuidAttribute") == "d6e690ae-2c3b-44fb-b983-ef57483bfee0",
    "The package GUID must match the permanent plugin GUID.");
Require(attributes.GetValueOrDefault("TargetFrameworkAttribute") == ".NETCoreApp,Version=v10.0",
    "The package framework must match Jellyfin 12.4.0.");
Console.WriteLine($"PASS assembly identity, framework and version {version}.");
return 0;

static void Require(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidDataException(message);
    }
}
