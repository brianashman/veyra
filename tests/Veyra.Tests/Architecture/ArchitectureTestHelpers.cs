using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Xml.Linq;

namespace Veyra.Tests.Architecture;

internal static class ArchitectureTestHelpers
{
    public static string FindRepositoryRoot()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory, "Veyra.slnx")))
            {
                return directory;
            }

            directory = Path.GetDirectoryName(directory);
        }

        throw new InvalidOperationException("Could not locate repository root containing Veyra.slnx.");
    }

    public static XDocument LoadProjectXml(string csprojPath)
    {
        return XDocument.Load(csprojPath);
    }

    public static HashSet<string> GetProjectReferences(XDocument projectXml)
    {
        HashSet<string> references = new(StringComparer.Ordinal);
        foreach (XElement element in projectXml.Descendants("ProjectReference"))
        {
            string? include = element.Attribute("Include")?.Value;
            if (!string.IsNullOrWhiteSpace(include))
            {
                string fileName = Path.GetFileNameWithoutExtension(include.Replace('\\', '/'));
                references.Add(fileName);
            }
        }

        return references;
    }

    public static IReadOnlyList<(string Name, string? PrivateAssets)> GetPackageReferences(XDocument projectXml)
    {
        List<(string Name, string? PrivateAssets)> packages = [];
        foreach (XElement element in projectXml.Descendants("PackageReference"))
        {
            string? include = element.Attribute("Include")?.Value;
            if (!string.IsNullOrWhiteSpace(include))
            {
                string? privateAssets = element.Attribute("PrivateAssets")?.Value
                    ?? element.Element("PrivateAssets")?.Value;
                packages.Add((include, privateAssets));
            }
        }

        return packages;
    }

    public static string GetAssemblyPath(string assemblyName)
    {
        string path = Path.Combine(AppContext.BaseDirectory, assemblyName + ".dll");
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Expected compiled assembly not found: {path}", path);
        }

        return path;
    }

    public static IReadOnlySet<string> ReadAssemblyReferences(string assemblyPath)
    {
        HashSet<string> references = new(StringComparer.Ordinal);
        using FileStream stream = File.OpenRead(assemblyPath);
        using PEReader peReader = new(stream);
        MetadataReader reader = peReader.GetMetadataReader();

        foreach (AssemblyReferenceHandle handle in reader.AssemblyReferences)
        {
            AssemblyReference reference = reader.GetAssemblyReference(handle);
            string name = reader.GetString(reference.Name);
            references.Add(name);
        }

        return references;
    }

    public static IReadOnlyList<MemberReferenceInfo> ReadMemberReferences(string assemblyPath)
    {
        List<MemberReferenceInfo> result = [];
        using FileStream stream = File.OpenRead(assemblyPath);
        using PEReader peReader = new(stream);
        MetadataReader reader = peReader.GetMetadataReader();

        foreach (MemberReferenceHandle handle in reader.MemberReferences)
        {
            MemberReference memberRef = reader.GetMemberReference(handle);
            string memberName = reader.GetString(memberRef.Name);
            string? declaringType = ResolveEntityTypeName(reader, memberRef.Parent);
            if (declaringType is not null)
            {
                result.Add(new MemberReferenceInfo(declaringType, memberName, memberRef.GetKind()));
            }
        }

        return result;
    }

    public static IReadOnlyList<NamespaceDependency> ReadInternalNamespaceDependencies(string assemblyPath, string rootNamespacePrefix)
    {
        List<NamespaceDependency> dependencies = [];
        using FileStream stream = File.OpenRead(assemblyPath);
        using PEReader peReader = new(stream);
        MetadataReader reader = peReader.GetMetadataReader();

        foreach (TypeDefinitionHandle typeDefHandle in reader.TypeDefinitions)
        {
            TypeDefinition typeDef = reader.GetTypeDefinition(typeDefHandle);
            string sourceNs = reader.GetString(typeDef.Namespace);
            if (!sourceNs.StartsWith(rootNamespacePrefix, StringComparison.Ordinal))
            {
                continue;
            }

            string sourceName = reader.GetString(typeDef.Name);
            string sourceFull = sourceNs + "." + sourceName;

            if (!typeDef.BaseType.IsNil)
            {
                AddDependencyIfInternal(reader, typeDef.BaseType, sourceNs, sourceFull, rootNamespacePrefix, dependencies);
            }

            foreach (InterfaceImplementationHandle ifaceHandle in typeDef.GetInterfaceImplementations())
            {
                InterfaceImplementation iface = reader.GetInterfaceImplementation(ifaceHandle);
                AddDependencyIfInternal(reader, iface.Interface, sourceNs, sourceFull, rootNamespacePrefix, dependencies);
            }

            foreach (FieldDefinitionHandle fieldHandle in typeDef.GetFields())
            {
                FieldDefinition field = reader.GetFieldDefinition(fieldHandle);
                ScanSignatureBlob(reader, field.Signature, sourceNs, sourceFull, rootNamespacePrefix, dependencies);
            }

            foreach (MethodDefinitionHandle methodHandle in typeDef.GetMethods())
            {
                MethodDefinition method = reader.GetMethodDefinition(methodHandle);
                ScanSignatureBlob(reader, method.Signature, sourceNs, sourceFull, rootNamespacePrefix, dependencies);
            }
        }

        return dependencies;
    }

    public static IReadOnlyList<string> LoadBannedSymbolIds(params string[] fileNames)
    {
        string repoRoot = FindRepositoryRoot();
        string analyzerDir = Path.Combine(repoRoot, "eng", "analyzers");
        List<string> symbols = [];

        foreach (string fileName in fileNames)
        {
            string fullPath = Path.Combine(analyzerDir, fileName);
            foreach (string rawLine in File.ReadLines(fullPath))
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith('#'))
                {
                    continue;
                }

                int semicolonIndex = line.IndexOf(';', StringComparison.Ordinal);
                string symbolId = semicolonIndex >= 0 ? line[..semicolonIndex].Trim() : line;
                if (symbolId.Length > 0)
                {
                    symbols.Add(symbolId);
                }
            }
        }

        return symbols;
    }

    private static string? ResolveEntityTypeName(MetadataReader reader, EntityHandle handle)
    {
        return handle.Kind switch
        {
            HandleKind.TypeReference => FormatTypeReference(reader, (TypeReferenceHandle)handle),
            HandleKind.TypeDefinition => FormatTypeDefinition(reader, (TypeDefinitionHandle)handle),
            _ => null,
        };
    }

    private static string FormatTypeReference(MetadataReader reader, TypeReferenceHandle handle)
    {
        TypeReference typeRef = reader.GetTypeReference(handle);
        string name = reader.GetString(typeRef.Name);
        if (typeRef.ResolutionScope.Kind == HandleKind.TypeReference)
        {
            return FormatTypeReference(reader, (TypeReferenceHandle)typeRef.ResolutionScope) + "." + name;
        }

        string ns = reader.GetString(typeRef.Namespace);
        return string.IsNullOrEmpty(ns) ? name : ns + "." + name;
    }

    private static string FormatTypeDefinition(MetadataReader reader, TypeDefinitionHandle handle)
    {
        TypeDefinition typeDef = reader.GetTypeDefinition(handle);
        string name = reader.GetString(typeDef.Name);
        string ns = reader.GetString(typeDef.Namespace);
        return string.IsNullOrEmpty(ns) ? name : ns + "." + name;
    }

    private static void AddDependencyIfInternal(
        MetadataReader reader,
        EntityHandle targetHandle,
        string sourceNamespace,
        string sourceType,
        string rootNamespacePrefix,
        List<NamespaceDependency> dependencies)
    {
        if (targetHandle.Kind != HandleKind.TypeDefinition)
        {
            return;
        }

        TypeDefinition targetDef = reader.GetTypeDefinition((TypeDefinitionHandle)targetHandle);
        string targetNs = reader.GetString(targetDef.Namespace);
        if (!targetNs.StartsWith(rootNamespacePrefix, StringComparison.Ordinal) ||
            string.Equals(sourceNamespace, targetNs, StringComparison.Ordinal))
        {
            return;
        }

        string targetType = targetNs + "." + reader.GetString(targetDef.Name);
        dependencies.Add(new NamespaceDependency(sourceNamespace, targetNs, sourceType, targetType));
    }

    private static void ScanSignatureBlob(
        MetadataReader reader,
        BlobHandle signatureHandle,
        string sourceNamespace,
        string sourceType,
        string rootNamespacePrefix,
        List<NamespaceDependency> dependencies)
    {
        BlobReader blob = reader.GetBlobReader(signatureHandle);
        if (blob.Length == 0)
        {
            return;
        }

        // Skip calling convention byte; scan remaining bytes conservatively for TypeDefOrRefEncoded tokens
        // referencing internal types via ECMA-335 decoding on known signature shapes is complex, so instead
        // use SignatureDecoder with a namespace-recording type provider.
        var provider = new NamespaceRecordingTypeProvider(reader, rootNamespacePrefix);
        try
        {
            byte header = blob.ReadByte();
            blob.Reset();
            var kind = (SignatureKind)(header & 0x0F);
            if (kind == SignatureKind.Field)
            {
                _ = new SignatureDecoder<string?, object?>(provider, reader, genericContext: null).DecodeFieldSignature(ref blob);
            }
            else if (kind == SignatureKind.Method)
            {
                _ = new SignatureDecoder<string?, object?>(provider, reader, genericContext: null).DecodeMethodSignature(ref blob);
            }
        }
        catch (BadImageFormatException)
        {
            return;
        }

        foreach ((string targetNs, string targetType) in provider.ReferencedTypes)
        {
            if (!string.Equals(sourceNamespace, targetNs, StringComparison.Ordinal))
            {
                dependencies.Add(new NamespaceDependency(sourceNamespace, targetNs, sourceType, targetType));
            }
        }
    }

    internal readonly record struct MemberReferenceInfo(string DeclaringType, string MemberName, MemberReferenceKind Kind);

    internal readonly record struct NamespaceDependency(string SourceNamespace, string TargetNamespace, string SourceType, string TargetType);

    private sealed class NamespaceRecordingTypeProvider : ISignatureTypeProvider<string?, object?>
    {
        private readonly MetadataReader _reader;
        private readonly string _rootNamespacePrefix;

        public NamespaceRecordingTypeProvider(MetadataReader reader, string rootNamespacePrefix)
        {
            _reader = reader;
            _rootNamespacePrefix = rootNamespacePrefix;
        }

        public List<(string Namespace, string TypeName)> ReferencedTypes { get; } = [];

        public string? GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
        {
            TypeDefinition def = _reader.GetTypeDefinition(handle);
            string ns = _reader.GetString(def.Namespace);
            if (ns.StartsWith(_rootNamespacePrefix, StringComparison.Ordinal))
            {
                string name = ns + "." + _reader.GetString(def.Name);
                ReferencedTypes.Add((ns, name));
                return name;
            }

            return null;
        }

        public string? GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
        {
            return null;
        }

        public string? GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind)
        {
            TypeSpecification spec = _reader.GetTypeSpecification(handle);
            return spec.DecodeSignature(this, genericContext);
        }

        public string? GetPrimitiveType(PrimitiveTypeCode typeCode) => null;

        public string? GetSZArrayType(string? elementType) => elementType;

        public string? GetArrayType(string? elementType, ArrayShape shape) => elementType;

        public string? GetByReferenceType(string? elementType) => elementType;

        public string? GetGenericInstantiation(string? genericType, System.Collections.Immutable.ImmutableArray<string?> typeArguments) => genericType;

        public string? GetGenericMethodParameter(object? genericContext, int index) => null;

        public string? GetGenericTypeParameter(object? genericContext, int index) => null;

        public string? GetFunctionPointerType(MethodSignature<string?> signature) => null;

        public string? GetModifiedType(string? modifier, string? unmodifiedType, bool isRequired) => unmodifiedType;

        public string? GetPinnedType(string? elementType) => elementType;

        public string? GetPointerType(string? elementType) => elementType;
    }
}
