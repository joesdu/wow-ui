using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;

namespace WowUI.LanguageServer;

/// <summary>
/// 100% Native AOT, zero-reflection PE metadata scanner powered by BCL <see cref="MetadataReader"/>.
/// Reads public classes, structs, interfaces, enums, properties, methods, fields, and constructors from
/// referenced NuGet/project <c>.dll</c> assemblies (discovered via <c>obj/project.assets.json</c> and
/// <c>bin/</c> outputs) so <c>.wowui</c> IntelliSense and Auto-<c>@using</c> work out-of-the-box even
/// when consuming WowUI libraries via NuGet packages outside the framework repo.
/// </summary>
internal static class AssemblyMetadataScanner
{
    private const int MaxAssembliesPerProject = 48;
    private const long MaxAssemblyBytes = 12 * 1024 * 1024;

    private static readonly string[] IgnoredAssemblyPrefixes =
    [
        "System.", "Microsoft.", "mscorlib", "netstandard", "WindowsBase",
        "Presentation", "SkiaSharp", "Avalonia.NImpeller", "xunit", "testhost",
        "Newtonsoft", "BenchmarkDotNet", "NuGet.", "Humanizer"
    ];

    /// <summary>
    /// Discovers relevant referenced <c>.dll</c> files for <paramref name="projectDirectory"/> by checking
    /// <c>bin/Debug</c>, <c>bin/Release</c>, and <c>obj/project.assets.json</c> (NuGet package cache).
    /// </summary>
    public static List<string> DiscoverReferencedAssemblies(string projectDirectory)
    {
        var byAssemblyName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(projectDirectory) || !Directory.Exists(projectDirectory))
        {
            return [];
        }

        var ownAssemblyNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var csproj in Directory.EnumerateFiles(projectDirectory, "*.csproj", SearchOption.TopDirectoryOnly))
            {
                ownAssemblyNames.Add(Path.GetFileNameWithoutExtension(csproj));
            }
        }
        catch
        {
            // Ignore directory enumeration errors.
        }

        // 1. Check local bin/Debug and bin/Release outputs (most accurate for ProjectReference + NuGet copy-local)
        ScanBinDirectory(Path.Combine(projectDirectory, "bin", "Debug"), byAssemblyName, ownAssemblyNames);
        ScanBinDirectory(Path.Combine(projectDirectory, "bin", "Release"), byAssemblyName, ownAssemblyNames);

        // 2. Check obj/project.assets.json so brand-new projects work right after `dotnet restore` even before first build!
        var assetsPath = Path.Combine(projectDirectory, "obj", "project.assets.json");
        if (File.Exists(assetsPath))
        {
            ScanProjectAssetsJson(assetsPath, byAssemblyName);
        }

        // Prioritize WowUI.* and reactive/MVVM libraries before third-party assemblies so large host apps
        // (with 50+ dependencies in bin/) never drop WowUI metadata assemblies due to MaxAssembliesPerProject.
        var list = new List<string>(Math.Min(byAssemblyName.Count, MaxAssembliesPerProject));
        foreach (var kv in byAssemblyName)
        {
            if (kv.Key.StartsWith("WowUI.", StringComparison.OrdinalIgnoreCase))
            {
                list.Add(kv.Value);
                if (list.Count >= MaxAssembliesPerProject) return list;
            }
        }
        foreach (var kv in byAssemblyName)
        {
            if (!kv.Key.StartsWith("WowUI.", StringComparison.OrdinalIgnoreCase))
            {
                list.Add(kv.Value);
                if (list.Count >= MaxAssembliesPerProject) break;
            }
        }
        return list;
    }

    private static void ScanBinDirectory(string binDir, Dictionary<string, string> byName, HashSet<string> ownAssemblyNames)
    {
        if (!Directory.Exists(binDir)) return;
        try
        {
            foreach (var dll in Directory.EnumerateFiles(binDir, "*.dll", SearchOption.AllDirectories))
            {
                var name = Path.GetFileNameWithoutExtension(dll);
                if (name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase)) continue;
                if (ownAssemblyNames.Contains(name)) continue;
                if (!ShouldIndexAssemblyName(name)) continue;
                if (!byName.ContainsKey(name))
                {
                    byName[name] = dll;
                }
            }
        }
        catch
        {
            // Ignore transient build IO errors.
        }
    }

    private static void ScanProjectAssetsJson(string assetsPath, Dictionary<string, string> byName)
    {
        try
        {
            using var fs = new FileStream(assetsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Length > 16 * 1024 * 1024) return;
            using var doc = JsonDocument.Parse(fs);
            var root = doc.RootElement;

            var packageFolders = new List<string>(2);
            if (root.TryGetProperty("packageFolders", out var pfEl) && pfEl.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in pfEl.EnumerateObject())
                {
                    if (!string.IsNullOrWhiteSpace(prop.Name) && Directory.Exists(prop.Name))
                    {
                        packageFolders.Add(prop.Name);
                    }
                }
            }
            if (packageFolders.Count == 0) return;

            var libPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (root.TryGetProperty("libraries", out var libsEl) && libsEl.ValueKind == JsonValueKind.Object)
            {
                foreach (var lib in libsEl.EnumerateObject())
                {
                    if (lib.Value.ValueKind != JsonValueKind.Object) continue;
                    if (lib.Value.TryGetProperty("type", out var tEl) &&
                        string.Equals(tEl.GetString(), "package", StringComparison.OrdinalIgnoreCase) &&
                        lib.Value.TryGetProperty("path", out var pEl) &&
                        pEl.ValueKind == JsonValueKind.String)
                    {
                        var rel = pEl.GetString();
                        if (!string.IsNullOrWhiteSpace(rel))
                        {
                            libPaths[lib.Name] = rel!;
                        }
                    }
                }
            }

            if (!root.TryGetProperty("targets", out var targetsEl) || targetsEl.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            foreach (var target in targetsEl.EnumerateObject())
            {
                if (target.Value.ValueKind != JsonValueKind.Object) continue;
                foreach (var pkg in target.Value.EnumerateObject())
                {
                    if (pkg.Value.ValueKind != JsonValueKind.Object) continue;
                    if (!libPaths.TryGetValue(pkg.Name, out var pkgRelPath)) continue;

                    TryCollectTargetAssets(pkg.Value, "compile", pkgRelPath, packageFolders, byName);
                    TryCollectTargetAssets(pkg.Value, "runtime", pkgRelPath, packageFolders, byName);
                }
                break; // First TFM is sufficient for metadata discovery
            }
        }
        catch
        {
            // Ignore malformed or mid-restore project.assets.json.
        }
    }

    private static void TryCollectTargetAssets(
        JsonElement pkgObj,
        string sectionName,
        string pkgRelPath,
        List<string> packageFolders,
        Dictionary<string, string> byName)
    {
        if (!pkgObj.TryGetProperty(sectionName, out var section) || section.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (var asset in section.EnumerateObject())
        {
            if (!asset.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) continue;
            var simpleName = Path.GetFileNameWithoutExtension(asset.Name);
            if (!ShouldIndexAssemblyName(simpleName)) continue;
            if (byName.ContainsKey(simpleName)) continue;

            var relAsset = asset.Name.Replace('/', Path.DirectorySeparatorChar);
            for (var i = 0; i < packageFolders.Count; i++)
            {
                var full = Path.Combine(packageFolders[i], pkgRelPath.Replace('/', Path.DirectorySeparatorChar), relAsset);
                if (File.Exists(full))
                {
                    byName[simpleName] = full;
                    break;
                }
            }
        }
    }

    private static bool ShouldIndexAssemblyName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (name.StartsWith("WowUI.", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.StartsWith("R3", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.StartsWith("CommunityToolkit.", StringComparison.OrdinalIgnoreCase)) return true;

        for (var i = 0; i < IgnoredAssemblyPrefixes.Length; i++)
        {
            if (name.StartsWith(IgnoredAssemblyPrefixes[i], StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Reads all public types and their public members from a managed PE <paramref name="dllPath"/>
    /// into an <see cref="IndexedCSharpFile"/> without loading the assembly or using runtime reflection.
    /// </summary>
    public static IndexedCSharpFile? ReadAssemblyMetadata(string dllPath)
    {
        if (string.IsNullOrWhiteSpace(dllPath) || !File.Exists(dllPath)) return null;

        try
        {
            using var fs = new FileStream(dllPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Length <= 0 || fs.Length > MaxAssemblyBytes) return null;

            using var peReader = new PEReader(fs);
            if (!peReader.HasMetadata) return null;

            var reader = peReader.GetMetadataReader();
            var uri = new Uri(Path.GetFullPath(dllPath)).AbsoluteUri;
            var emptyRange = new LspRange(new LspPosition(0, 0), new LspPosition(0, 0));
            var types = new List<IndexedCSharpType>(64);
            var typeProvider = new MetadataTypeNameProvider();

            foreach (var typeHandle in reader.TypeDefinitions)
            {
                var td = reader.GetTypeDefinition(typeHandle);
                var attrs = td.Attributes;
                var visibility = attrs & TypeAttributes.VisibilityMask;
                if (visibility != TypeAttributes.Public) continue;

                var rawName = reader.GetString(td.Name);
                if (string.IsNullOrEmpty(rawName) || rawName[0] == '<') continue;

                var ns = reader.GetString(td.Namespace);
                if (string.IsNullOrEmpty(ns)) continue;

                var simpleName = StripGenericArity(rawName, out var typeParamCount);
                var baseTypeName = ResolveTypeName(reader, td.BaseType);
                var isEnum = string.Equals(baseTypeName, "Enum", StringComparison.Ordinal) ||
                             string.Equals(baseTypeName, "System.Enum", StringComparison.Ordinal);
                var isValueType = string.Equals(baseTypeName, "ValueType", StringComparison.Ordinal) ||
                                  string.Equals(baseTypeName, "System.ValueType", StringComparison.Ordinal);
                var isInterface = (attrs & TypeAttributes.Interface) != 0;
                var isAbstract = (attrs & TypeAttributes.Abstract) != 0;
                var isSealed = (attrs & TypeAttributes.Sealed) != 0;
                var isStatic = isAbstract && isSealed && !isInterface;

                var kind = isEnum ? "enum"
                    : isInterface ? "interface"
                    : isValueType ? "struct"
                    : "class";

                var baseTypes = new List<string>(4);
                if (!string.IsNullOrEmpty(baseTypeName) &&
                    baseTypeName is not "Object" and not "System.Object" and not "ValueType" and not "System.ValueType" and not "Enum" and not "System.Enum")
                {
                    baseTypes.Add(baseTypeName);
                }

                var members = new List<IndexedScriptMember>();
                var seenMemberNames = new HashSet<string>(StringComparer.Ordinal);
                var hasExplicitCtor = false;
                var hasPublicParamlessCtor = false;

                // 1. Enum members & public fields
                foreach (var fieldHandle in td.GetFields())
                {
                    var fd = reader.GetFieldDefinition(fieldHandle);
                    var fAttrs = fd.Attributes;
                    if ((fAttrs & FieldAttributes.FieldAccessMask) != FieldAttributes.Public) continue;
                    var fName = reader.GetString(fd.Name);
                    if (string.IsNullOrEmpty(fName) || fName == "value__" || fName[0] == '<') continue;

                    var isFieldStatic = (fAttrs & FieldAttributes.Static) != 0 || isEnum;
                    var fType = isEnum ? simpleName : SafeDecodeFieldType(fd, typeProvider);
                    var sig = isEnum ? $"{simpleName}.{fName}" : $"public {(isFieldStatic ? "static " : string.Empty)}{fType} {fName}";
                    var isWritable = (fAttrs & (FieldAttributes.InitOnly | FieldAttributes.Literal)) == 0 && !isEnum;

                    if (seenMemberNames.Add(fName))
                    {
                        members.Add(new IndexedScriptMember(
                            fName,
                            ScriptMemberKind.Field,
                            fType,
                            sig,
                            emptyRange,
                            emptyRange,
                            OwnerTypeName: simpleName,
                            IsPublic: true,
                            IsStatic: isFieldStatic,
                            IsWritable: isWritable,
                            SourceUri: uri));
                    }
                }

                // 2. Public properties
                if (!isEnum)
                {
                    foreach (var propHandle in td.GetProperties())
                    {
                        var pd = reader.GetPropertyDefinition(propHandle);
                        var accessors = pd.GetAccessors();
                        var getter = !accessors.Getter.IsNil ? reader.GetMethodDefinition(accessors.Getter) : default;
                        var setter = !accessors.Setter.IsNil ? reader.GetMethodDefinition(accessors.Setter) : default;

                        var getterPublic = !accessors.Getter.IsNil && (getter.Attributes & MethodAttributes.MemberAccessMask) == MethodAttributes.Public;
                        var setterPublic = !accessors.Setter.IsNil && (setter.Attributes & MethodAttributes.MemberAccessMask) == MethodAttributes.Public;
                        if (!getterPublic && !setterPublic) continue;

                        var pName = reader.GetString(pd.Name);
                        if (string.IsNullOrEmpty(pName) || pName == "Item") continue;

                        var isPropStatic = (!accessors.Getter.IsNil && (getter.Attributes & MethodAttributes.Static) != 0)
                            || (!accessors.Setter.IsNil && (setter.Attributes & MethodAttributes.Static) != 0);
                        var pType = SafeDecodePropertyType(pd, typeProvider);
                        var accessStr = setterPublic ? "{ get; set; }" : "{ get; }";
                        var sig = $"public {(isPropStatic ? "static " : string.Empty)}{pType} {pName} {accessStr}";

                        if (seenMemberNames.Add(pName))
                        {
                            members.Add(new IndexedScriptMember(
                                pName,
                                ScriptMemberKind.Property,
                                pType,
                                sig,
                                emptyRange,
                                emptyRange,
                                OwnerTypeName: simpleName,
                                IsPublic: true,
                                IsStatic: isPropStatic,
                                IsWritable: setterPublic,
                                IsReadOnlyProperty: !setterPublic,
                                SourceUri: uri));
                        }
                    }

                    // 3. Public methods & constructors
                    foreach (var methodHandle in td.GetMethods())
                    {
                        var md = reader.GetMethodDefinition(methodHandle);
                        var mAttrs = md.Attributes;
                        var mName = reader.GetString(md.Name);
                        var isMethodPublic = (mAttrs & MethodAttributes.MemberAccessMask) == MethodAttributes.Public;

                        if (mName == ".ctor")
                        {
                            hasExplicitCtor = true;
                            if (isMethodPublic && IsZeroOrAllOptionalConstructor(reader, md))
                            {
                                hasPublicParamlessCtor = true;
                            }
                            continue;
                        }

                        if (!isMethodPublic) continue;
                        if ((mAttrs & MethodAttributes.SpecialName) != 0) continue; // skip get_/set_/add_/remove_/op_
                        if (string.IsNullOrEmpty(mName) || mName[0] == '<') continue;
                        if (mName is "GetType" or "MemberwiseClone" or "Finalize") continue;

                        var isMethodStatic = (mAttrs & MethodAttributes.Static) != 0;
                        var (retType, paramList) = SafeDecodeMethodSignature(reader, md, typeProvider);
                        var sig = $"public {(isMethodStatic ? "static " : string.Empty)}{retType} {mName}({paramList})";

                        if (seenMemberNames.Add(mName))
                        {
                            members.Add(new IndexedScriptMember(
                                mName,
                                ScriptMemberKind.Method,
                                retType,
                                sig,
                                emptyRange,
                                emptyRange,
                                OwnerTypeName: simpleName,
                                IsPublic: true,
                                IsStatic: isMethodStatic,
                                SourceUri: uri));
                        }
                    }
                }

                var typeSig = typeParamCount > 0
                    ? $"public {kind} {simpleName}<{new string(',', typeParamCount - 1)}>"
                    : $"public {kind} {simpleName}";

                var staticSlots = new List<IndexedSlot>();
                var seenSlotNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var hasDeclaredSlotsAttr = false;
                var attrHasDefaultSlot = false;
                var attrHasDynamicSlots = false;

                if (!isEnum && !isInterface)
                {
                    hasDeclaredSlotsAttr = TryReadDeclaredSlotsAttributes(
                        reader,
                        td,
                        uri,
                        emptyRange,
                        out attrHasDefaultSlot,
                        out attrHasDynamicSlots,
                        staticSlots,
                        seenSlotNames);

                    // Merge conventional public writable WowSlot? "*Slot" properties (e.g. LeadingSlot -> "leading",
                    // FooterSlot -> "footer") so portal-backed and pre-attribute NuGet assemblies still get named slot
                    // completion and never suffer false-positive WOW030 diagnostics.
                    for (var m = 0; m < members.Count; m++)
                    {
                        var mem = members[m];
                        if (mem.Kind == ScriptMemberKind.Property
                            && mem.IsPublic
                            && !mem.IsStatic
                            && mem.IsWritable
                            && IsWowSlotTypeName(mem.TypeName)
                            && TryInferSlotNameFromProperty(mem.Name, out var inferredSlot)
                            && seenSlotNames.Add(inferredSlot))
                        {
                            staticSlots.Add(new IndexedSlot(inferredSlot, emptyRange, uri));
                        }
                    }
                }

                types.Add(new IndexedCSharpType(
                    Name: simpleName,
                    Kind: kind,
                    Namespace: ns,
                    Signature: typeSig,
                    Uri: uri,
                    Range: emptyRange,
                    NameRange: emptyRange,
                    BodyStartOffset: 0,
                    BodyEndOffset: 0,
                    BaseTypes: baseTypes,
                    Members: members,
                    IsAbstract: isAbstract,
                    IsStatic: isStatic,
                    IsPartial: false,
                    TypeParamCount: typeParamCount,
                    HasExplicitConstructors: hasExplicitCtor,
                    HasPublicParameterlessConstructor: !hasExplicitCtor || hasPublicParamlessCtor,
                    StaticSlots: staticSlots.Count > 0 ? staticSlots : null,
                    HasDefaultSlot: hasDeclaredSlotsAttr ? attrHasDefaultSlot : !isAbstract,
                    HasDynamicSlots: hasDeclaredSlotsAttr && attrHasDynamicSlots,
                    IsMetadata: true,
                    HasKnownSlotMetadata: hasDeclaredSlotsAttr));
            }

            if (types.Count == 0) return null;

            var normPath = WowUI.Compiler.Core.WowUiPathResolver.NormalizePath(Path.GetFullPath(dllPath));
            return new IndexedCSharpFile(
                Uri: uri,
                OriginalPath: dllPath,
                NormalizedPath: normPath,
                SourceText: string.Empty,
                Namespace: string.Empty,
                Usings: [],
                UsingAliases: new Dictionary<string, string>(StringComparer.Ordinal),
                Types: types,
                IsOpenBuffer: false);
        }
        catch
        {
            return null;
        }
    }

    private static bool IsZeroOrAllOptionalConstructor(MetadataReader reader, MethodDefinition md)
    {
        var anyNonOptional = false;
        foreach (var ph in md.GetParameters())
        {
            var p = reader.GetParameter(ph);
            if (p.SequenceNumber == 0) continue; // return parameter
            if ((p.Attributes & ParameterAttributes.Optional) == 0)
            {
                anyNonOptional = true;
                break;
            }
        }
        return !anyNonOptional;
    }

    private static bool TryReadDeclaredSlotsAttributes(
        MetadataReader reader,
        TypeDefinition td,
        string uri,
        LspRange emptyRange,
        out bool hasDefaultSlot,
        out bool hasDynamicSlots,
        List<IndexedSlot> staticSlots,
        HashSet<string> seenSlotNames)
    {
        hasDefaultSlot = false;
        hasDynamicSlots = false;
        var foundAny = false;

        foreach (var attrHandle in td.GetCustomAttributes())
        {
            var ca = reader.GetCustomAttribute(attrHandle);
            if (!IsWowDeclaredSlotsAttribute(reader, ca.Constructor))
            {
                continue;
            }

            try
            {
                var blob = reader.GetBlobReader(ca.Value);
                if (blob.Length < 8 || blob.ReadUInt16() != 0x0001)
                {
                    continue;
                }

                var def = blob.ReadBoolean();
                var dyn = blob.ReadBoolean();
                var count = blob.ReadUInt32();

                foundAny = true;
                if (def) hasDefaultSlot = true;
                if (dyn) hasDynamicSlots = true;

                if (count != uint.MaxValue && count <= 256)
                {
                    for (uint i = 0; i < count; i++)
                    {
                        var slotName = blob.ReadSerializedString();
                        if (!string.IsNullOrWhiteSpace(slotName))
                        {
                            var trimmed = slotName.Trim();
                            if (seenSlotNames.Add(trimmed))
                            {
                                staticSlots.Add(new IndexedSlot(trimmed, emptyRange, uri));
                            }
                        }
                    }
                }
            }
            catch
            {
                // Ignore malformed custom attribute blobs.
            }
        }

        return foundAny;
    }

    private static bool IsWowDeclaredSlotsAttribute(MetadataReader reader, EntityHandle ctorHandle)
    {
        try
        {
            EntityHandle attrTypeHandle;
            if (ctorHandle.Kind == HandleKind.MemberReference)
            {
                attrTypeHandle = reader.GetMemberReference((MemberReferenceHandle)ctorHandle).Parent;
            }
            else if (ctorHandle.Kind == HandleKind.MethodDefinition)
            {
                attrTypeHandle = reader.GetMethodDefinition((MethodDefinitionHandle)ctorHandle).GetDeclaringType();
            }
            else
            {
                return false;
            }

            if (attrTypeHandle.Kind == HandleKind.TypeReference)
            {
                var tr = reader.GetTypeReference((TypeReferenceHandle)attrTypeHandle);
                return string.Equals(reader.GetString(tr.Name), "WowDeclaredSlotsAttribute", StringComparison.Ordinal)
                    && string.Equals(reader.GetString(tr.Namespace), "WowUI.Core", StringComparison.Ordinal);
            }

            if (attrTypeHandle.Kind == HandleKind.TypeDefinition)
            {
                var td = reader.GetTypeDefinition((TypeDefinitionHandle)attrTypeHandle);
                return string.Equals(reader.GetString(td.Name), "WowDeclaredSlotsAttribute", StringComparison.Ordinal)
                    && string.Equals(reader.GetString(td.Namespace), "WowUI.Core", StringComparison.Ordinal);
            }
        }
        catch
        {
            // Ignore unreadable metadata handles.
        }

        return false;
    }

    private static bool IsWowSlotTypeName(string typeName)
    {
        if (string.IsNullOrWhiteSpace(typeName)) return false;
        var clean = typeName.Trim().TrimEnd('?');
        return string.Equals(clean, "WowSlot", StringComparison.Ordinal)
            || clean.EndsWith(".WowSlot", StringComparison.Ordinal);
    }

    private static bool TryInferSlotNameFromProperty(string propertyName, out string slotName)
    {
        slotName = string.Empty;
        if (string.IsNullOrEmpty(propertyName)
            || !propertyName.EndsWith("Slot", StringComparison.Ordinal)
            || propertyName.Length <= 4
            || string.Equals(propertyName, "DefaultSlot", StringComparison.Ordinal))
        {
            return false;
        }

        slotName = propertyName[..^4].ToLowerInvariant();
        return slotName.Length > 0;
    }

    private static string ResolveTypeName(MetadataReader reader, EntityHandle handle)
    {
        if (handle.IsNil) return string.Empty;
        try
        {
            if (handle.Kind == HandleKind.TypeReference)
            {
                var tr = reader.GetTypeReference((TypeReferenceHandle)handle);
                var simple = StripGenericArity(reader.GetString(tr.Name), out _);
                var ns = reader.GetString(tr.Namespace);
                return !string.IsNullOrEmpty(ns) ? $"{ns}.{simple}" : simple;
            }
            if (handle.Kind == HandleKind.TypeDefinition)
            {
                var td = reader.GetTypeDefinition((TypeDefinitionHandle)handle);
                var simple = StripGenericArity(reader.GetString(td.Name), out _);
                var ns = reader.GetString(td.Namespace);
                return !string.IsNullOrEmpty(ns) ? $"{ns}.{simple}" : simple;
            }
            if (handle.Kind == HandleKind.TypeSpecification)
            {
                var ts = reader.GetTypeSpecification((TypeSpecificationHandle)handle);
                return ts.DecodeSignature(new MetadataTypeNameProvider(), genericContext: null);
            }
        }
        catch
        {
            // Ignore undecodable base handle.
        }
        return string.Empty;
    }

    private static string SafeDecodeFieldType(FieldDefinition fd, MetadataTypeNameProvider provider)
    {
        try { return fd.DecodeSignature(provider, genericContext: null); }
        catch { return "object"; }
    }

    private static string SafeDecodePropertyType(PropertyDefinition pd, MetadataTypeNameProvider provider)
    {
        try { return pd.DecodeSignature(provider, genericContext: null).ReturnType; }
        catch { return "object"; }
    }

    private static (string ReturnType, string ParamList) SafeDecodeMethodSignature(
        MetadataReader reader,
        MethodDefinition md,
        MetadataTypeNameProvider provider)
    {
        try
        {
            var sig = md.DecodeSignature(provider, genericContext: null);
            var paramNames = new Dictionary<int, string>();
            foreach (var ph in md.GetParameters())
            {
                var p = reader.GetParameter(ph);
                if (p.SequenceNumber > 0)
                {
                    paramNames[p.SequenceNumber] = reader.GetString(p.Name);
                }
            }

            if (sig.ParameterTypes.Length == 0)
            {
                return (sig.ReturnType, string.Empty);
            }

            var sb = new StringBuilder();
            for (var i = 0; i < sig.ParameterTypes.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(sig.ParameterTypes[i]);
                if (paramNames.TryGetValue(i + 1, out var pName) && !string.IsNullOrEmpty(pName))
                {
                    sb.Append(' ').Append(pName);
                }
            }
            return (sig.ReturnType, sb.ToString());
        }
        catch
        {
            return ("void", string.Empty);
        }
    }

    private static string StripGenericArity(string name, out int arity)
    {
        arity = 0;
        var tick = name.IndexOf('`');
        if (tick < 0) return name;
        _ = int.TryParse(name.AsSpan(tick + 1), out arity);
        return name.Substring(0, tick);
    }

    private sealed class MetadataTypeNameProvider : ISignatureTypeProvider<string, object?>
    {
        public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode switch
        {
            PrimitiveTypeCode.Void => "void",
            PrimitiveTypeCode.Boolean => "bool",
            PrimitiveTypeCode.Byte => "byte",
            PrimitiveTypeCode.SByte => "sbyte",
            PrimitiveTypeCode.Char => "char",
            PrimitiveTypeCode.Int16 => "short",
            PrimitiveTypeCode.UInt16 => "ushort",
            PrimitiveTypeCode.Int32 => "int",
            PrimitiveTypeCode.UInt32 => "uint",
            PrimitiveTypeCode.Int64 => "long",
            PrimitiveTypeCode.UInt64 => "ulong",
            PrimitiveTypeCode.Single => "float",
            PrimitiveTypeCode.Double => "double",
            PrimitiveTypeCode.String => "string",
            PrimitiveTypeCode.Object => "object",
            PrimitiveTypeCode.IntPtr => "nint",
            PrimitiveTypeCode.UIntPtr => "nuint",
            _ => typeCode.ToString()
        };

        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
        {
            var td = reader.GetTypeDefinition(handle);
            return StripGenericArity(reader.GetString(td.Name), out _);
        }

        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
        {
            var tr = reader.GetTypeReference(handle);
            return StripGenericArity(reader.GetString(tr.Name), out _);
        }

        public string GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind)
        {
            var ts = reader.GetTypeSpecification(handle);
            return ts.DecodeSignature(this, genericContext);
        }

        public string GetSZArrayType(string elementType) => elementType + "[]";
        public string GetArrayType(string elementType, ArrayShape shape) => elementType + "[]";
        public string GetByReferenceType(string elementType) => "ref " + elementType;
        public string GetPointerType(string elementType) => elementType + "*";
        public string GetPinnedType(string elementType) => elementType;
        public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType;
        public string GetGenericMethodParameter(object? genericContext, int index) => $"TMethod{index}";
        public string GetGenericTypeParameter(object? genericContext, int index) => index == 0 ? "T" : $"T{index}";
        public string GetFunctionPointerType(MethodSignature<string> signature) => "nint";

        public string GetGenericInstantiation(string genericType, System.Collections.Immutable.ImmutableArray<string> typeArguments)
        {
            if (string.Equals(genericType, "Nullable", StringComparison.Ordinal) && typeArguments.Length == 1)
            {
                return typeArguments[0] + "?";
            }
            return $"{genericType}<{string.Join(", ", typeArguments)}>";
        }
    }
}
