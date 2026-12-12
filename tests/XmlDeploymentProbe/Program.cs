using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using Bing.Swashbuckle;
using Bing.Swashbuckle.XmlComments;
using XmlDeploymentFixtures;

internal static class Program
{
    private const string SourceName = "XmlDeploymentFixtures.ISource`2";
    private const string EqualName = "XmlDeploymentFixtures.IEqual`2";
    private const string MismatchName = "XmlDeploymentFixtures.IMismatch`2";
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    public static int Main(string[] args)
    {
        var arguments = ParseArguments(args);
        var output = arguments["result"];
        var run = new ProbeResult
        {
            Framework = RuntimeInformation.FrameworkDescription,
            OperatingSystem = RuntimeInformation.OSDescription,
            Architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            Mode = arguments["mode"],
            Compiler = arguments["compiler"],
            ExpectedMetadata = arguments["expected-metadata"],
            FixtureXmlSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(arguments["xml"])))
        };
        AssemblyLoadContext context = null;
        try
        {
            Directory.CreateDirectory(arguments["work-directory"]);
            var fixture = LoadFixture(arguments, out context);
            run.AssemblyIdentity = fixture.FullName;
            run.AssemblyLocation = fixture.Location;
            run.ModulePath = fixture.ManifestModule.FullyQualifiedName;
            run.ModuleVersionId = fixture.ManifestModule.ModuleVersionId;
            run.MetadataReadable = HasMatchingMetadata(fixture.ManifestModule, out var metadataReason);
            run.MetadataObservation = metadataReason;
            Require(run.MetadataReadable == (run.ExpectedMetadata == "readable"),
                $"Expected metadata '{run.ExpectedMetadata}', observed '{metadataReason}'.");

            var source = fixture.GetType(SourceName, throwOnError: true);
            var equal = fixture.GetType(EqualName, throwOnError: true);
            var mismatch = fixture.GetType(MismatchName, throwOnError: true);
            ValidateCompiledFixture(source, equal, mismatch);
            var compilerXml = XDocument.Load(arguments["xml"]);
            foreach (var member in new[] { "Return", "Echo", "Value", "Generic" })
            {
                RunMember(run, arguments, compilerXml, fixture, source, equal, member,
                    run.MetadataReadable, "equal-direct-binding");
                if (member != "Generic")
                    RunMember(run, arguments, compilerXml, fixture, source, mismatch, member,
                        expectedSuccess: false, "annotation-mismatch");
            }
            foreach (var member in new[] { "Flow", "Oblivious" })
                RunMember(run, arguments, compilerXml, fixture, source, equal, member,
                    expectedSuccess: false, "unproved-" + member.ToLowerInvariant());

            RunDefaultInterfaceSlot(run, arguments, compilerXml, fixture);
            RunExplicitTextControl(run, arguments, compilerXml, fixture, source, equal);
            if (string.IsNullOrWhiteSpace(fixture.Location))
                RunNoLocationControl(run, fixture);
        }
        catch (Exception error)
        {
            run.FatalError = error.ToString();
        }
        finally
        {
            context?.Unload();
        }

        run.Passed = run.FatalError == null && run.Cases.Count > 0 && run.Cases.All(item => item.Passed);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)));
        File.WriteAllText(output, JsonSerializer.Serialize(run, ProbeJsonContext.Default.ProbeResult));
        Console.WriteLine($"{run.Mode}: {run.Cases.Count(item => item.Passed)}/{run.Cases.Count} checks; metadata={run.MetadataObservation}; passed={run.Passed}");
        if (run.FatalError != null)
            Console.Error.WriteLine(run.FatalError);
        foreach (var failure in run.Cases.Where(item => !item.Passed))
            Console.Error.WriteLine($"{failure.Name}: {failure.Diagnostic}");
        return run.Passed ? 0 : 1;
    }

    private static Assembly LoadFixture(Dictionary<string, string> arguments, out AssemblyLoadContext context)
    {
        context = null;
        if (arguments["mode"] == "self")
            return typeof(ISource<,>).Assembly;
        context = new AssemblyLoadContext("xml-deployment-" + Guid.NewGuid().ToString("N"), isCollectible: true);
        var path = Path.GetFullPath(arguments["fixture"]);
        if (arguments["mode"] == "file")
            return context.LoadFromAssemblyPath(path);
        Require(arguments["mode"] == "memory", "Unknown loading mode.");
        using var stream = new MemoryStream(File.ReadAllBytes(path), writable: false);
        return context.LoadFromStream(stream);
    }

    private static bool HasMatchingMetadata(Module module, out string observation)
    {
        var path = module.FullyQualifiedName;
        if (!File.Exists(path))
        {
            observation = "No readable module file: " + path;
            return false;
        }
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        var mvid = metadata.GetGuid(metadata.GetModuleDefinition().Mvid);
        Require(mvid == module.ModuleVersionId, "The module file must match the loaded assembly MVID.");
        observation = "PE metadata and loaded MVID match";
        return true;
    }

    private static void ValidateCompiledFixture(Type source, Type equal, Type mismatch)
    {
        Require(source.IsInterface && equal.IsInterface && mismatch.IsInterface, "Real interface fixtures must survive loading/publishing.");
        foreach (var destination in new[] { equal, mismatch })
        {
            var bindings = destination.GetInterfaces().Where(type => type.IsGenericType && type.GetGenericTypeDefinition() == source).ToArray();
            Require(bindings.Length == 2, "The fixture must contain two constructed bindings to the same interface.");
            var left = destination.GetGenericArguments()[0];
            Require(bindings.Count(type => type.GetGenericArguments()[0] == left && type.GetGenericArguments()[1] == typeof(int)) == 1,
                "The direct nullable binding must target the destination's first generic parameter.");
            Require(destination.GetMethod("Return", Declared) != null && destination.GetProperty("Value", Declared) != null,
                "The redeclared method and property must be present in metadata.");
        }
        Require(source.GetMethod("Generic", Declared).IsGenericMethodDefinition, "The generic-method refusal control must be generic.");
        Require(source.GetMethod("Flow", Declared).ReturnParameter.GetCustomAttributesData()
            .Any(attribute => attribute.AttributeType.FullName == "System.Diagnostics.CodeAnalysis.MaybeNullAttribute"),
            "The flow refusal control must retain its real MaybeNullAttribute.");
        Require(equal.GetMethod("Flow", Declared).ReturnParameter.GetCustomAttributesData()
            .Any(attribute => attribute.AttributeType.FullName == "System.Diagnostics.CodeAnalysis.NotNullAttribute"),
            "The destination flow refusal control must retain its different NotNullAttribute.");
        Require(equal.GetMethod("Echo", Declared).GetParameters().Single().Name == "targetValue", "Parameter names must survive deployment.");
    }

    private static void RunMember(ProbeResult run, Dictionary<string, string> arguments, XDocument compilerXml,
        Assembly fixture, Type source, Type destination, string name, bool expectedSuccess, string category)
    {
        var sourceId = MemberId(source, name);
        var destinationId = MemberId(destination, name);
        foreach (var explicitCref in new[] { false, true })
        {
            var item = new CaseResult
            {
                Name = $"{category}/{name}/{(explicitCref ? "explicit" : "implicit")}",
                Expected = expectedSuccess ? "resolved-and-remapped" : explicitCref ? "conservative-ambiguity-diagnostic" : "no-matching-interface-target-diagnostic",
                SourceId = sourceId,
                DestinationId = destinationId
            };
            run.Cases.Add(item);
            var path = Path.Combine(arguments["work-directory"], $"{category}-{name}-{explicitCref}.xml");
            var sourceXml = CompiledMember(compilerXml, sourceId);
            var destinationXml = CompiledMember(compilerXml, destinationId);
            var placeholder = destinationXml.Descendants("inheritdoc").Single();
            if (explicitCref)
                placeholder.SetAttributeValue("cref", sourceId);
            WriteMembers(path, sourceXml, destinationXml);

            try
            {
                var document = Build(fixture, path);
                var navigator = document.CreateNavigator();
                var merged = XElement.Parse(navigator.OuterXml).Element("members").Elements("member")
                    .Single(member => (string)member.Attribute("name") == destinationId);
                merged.Save(Path.ChangeExtension(path, ".merged.xml"));
                Require(expectedSuccess, "The unproved binding unexpectedly resolved.");
                Require(!merged.Descendants("inheritdoc").Any(), "The placeholder must be fully expanded.");
                Require((string)merged.Element("summary").Element("typeparamref").Attribute("name") == "TLeft",
                    "The XML type reference must map to TLeft.");
                if (name == "Echo")
                {
                    Require((string)merged.Element("param").Attribute("name") == "targetValue", "The parameter section must be remapped.");
                    Require((string)merged.Element("summary").Element("paramref").Attribute("name") == "targetValue", "The inline parameter reference must be remapped.");
                }
                item.Passed = true;
                item.Diagnostic = "Real XML document built; references remapped.";
            }
            catch (InvalidOperationException error)
            {
                // 不接受任意抛错：隐式路径没有可证明的来源，显式路径仍不能猜测泛型绑定。
                var expectedDiagnostic = explicitCref
                    ? "Cannot map type parameter 'TElement' because its source binding is ambiguous."
                    : "Implicit inheritdoc target was not found in the registered XML documents (no base or interface members were found); specify cref to select a target.";
                item.Diagnostic = error.Message;
                item.Passed = !expectedSuccess && error.Message.Contains(expectedDiagnostic, StringComparison.Ordinal)
                    && error.Message.Contains(destinationId, StringComparison.Ordinal)
                    && error.Message.Contains(path, StringComparison.Ordinal);
            }
        }
    }

    private static void RunDefaultInterfaceSlot(ProbeResult run, Dictionary<string, string> arguments,
        XDocument compilerXml, Assembly fixture)
    {
        var item = new CaseResult
        {
            Name = "default-interface-explicit-root-slot/implicit",
            Expected = run.MetadataReadable ? "resolved-root-slot-and-remapped-parameter" : "unavailable-explicit-slot-rejected-without-name-guessing"
        };
        run.Cases.Add(item);
        try
        {
            var root = fixture.GetType("XmlDeploymentFixtures.IDefaultRoot`1", throwOnError: true);
            var decoy = fixture.GetType("XmlDeploymentFixtures.IDefaultDecoy`1", throwOnError: true);
            var destination = fixture.GetType("XmlDeploymentFixtures.IDefaultExplicit`1", throwOnError: true);
            var body = destination.GetMethods(Declared | BindingFlags.NonPublic).Single();
            Require(root.IsInterface && decoy.IsInterface && destination.IsInterface,
                "The default-interface fixture must retain three real interfaces.");
            Require(body.IsPrivate && body.IsVirtual && !body.IsAbstract && body.GetMethodBody()?.GetILAsByteArray()?.Length > 0,
                "The destination must retain a real private virtual default interface implementation body.");
            Require(body.Name.EndsWith(".Transform", StringComparison.Ordinal) && body.GetParameters().Single().Name == "explicitValue",
                "The default interface body must retain its qualified explicit implementation name and renamed parameter.");
            Require(root.GetMethod("Transform", Declared).GetParameters().Single().Name == "rootValue" &&
                    decoy.GetMethod("Transform", Declared).GetParameters().Single().Name == "decoyValue",
                "The real root and same-name decoy slots must retain distinct parameter names.");
            var inherited = destination.GetInterfaces().Select(type => type.GetGenericTypeDefinition()).ToArray();
            Require(inherited.Length == 2 && inherited.Contains(root) && inherited.Contains(decoy),
                "Both same-name interface slots must be inherited by the explicit implementation owner.");

            item.SourceId = MemberId(root, "Transform");
            var decoyId = MemberId(decoy, "Transform");
            var destinationXml = new XElement(compilerXml.Root.Element("members").Elements("member").Single(member =>
                ((string)member.Attribute("name")).StartsWith("M:" + destination.FullName + ".", StringComparison.Ordinal)));
            item.DestinationId = (string)destinationXml.Attribute("name");
            Require(item.DestinationId.Contains("#Transform(`0)", StringComparison.Ordinal),
                "The destination input must use the actual compiler-generated explicit implementation XML ID.");
            Require(destinationXml.Elements("inheritdoc").Single().Attribute("cref") == null,
                "The slot test must use implicit inheritdoc rather than an explicit source override.");
            var sourceXml = CompiledMember(compilerXml, item.SourceId);
            var decoyXml = CompiledMember(compilerXml, decoyId);
            Require(!sourceXml.Descendants("typeparamref").Any() && !decoyXml.Descendants("typeparamref").Any(),
                "The slot test must not depend on the separate nullable-generic-reference rejection path.");
            var path = Path.Combine(arguments["work-directory"], "default-interface-explicit-root-slot.xml");
            new XDocument(new XElement("doc", new XElement("members", sourceXml, decoyXml, destinationXml))).Save(path);

            try
            {
                var navigator = Build(fixture, path).CreateNavigator();
                var merged = XElement.Parse(navigator.OuterXml).Element("members").Elements("member")
                    .Single(member => (string)member.Attribute("name") == item.DestinationId);
                merged.Save(Path.ChangeExtension(path, ".merged.xml"));
                Require(run.MetadataReadable, "The explicit slot unexpectedly resolved without readable module metadata.");
                Require(!merged.Descendants("inheritdoc").Any(), "The default interface placeholder must be fully expanded.");
                Require(merged.Element("summary").Value.StartsWith("Root dispatch slot for ", StringComparison.Ordinal) &&
                    (string)merged.Element("summary").Element("paramref").Attribute("name") == "explicitValue",
                    "The actual root slot summary must be inherited and its inline parameter renamed.");
                Require((string)merged.Element("param").Attribute("name") == "explicitValue" &&
                    merged.Element("param").Value == "Root-slot input.",
                    "The root-slot parameter section must be inherited and renamed.");
                Require(!merged.Value.Contains("decoy", StringComparison.OrdinalIgnoreCase),
                    "The unrelated same-name interface documentation must not be selected.");
                item.Passed = true;
                item.Diagnostic = "Real compiler XML inherited from the MethodImpl root slot; rootValue remapped to explicitValue; same-name decoy excluded.";
            }
            catch (InvalidOperationException error)
            {
                item.Diagnostic = error.Message;
                item.Passed = !run.MetadataReadable && error.Message.Contains(
                    "Implicit inheritdoc target was not found in the registered XML documents (no base or interface members were found); specify cref to select a target.", StringComparison.Ordinal)
                    && error.Message.Contains(item.DestinationId, StringComparison.Ordinal)
                    && error.Message.Contains(path, StringComparison.Ordinal);
            }
        }
        catch (Exception error) { item.Diagnostic = error.ToString(); }
    }

    private static void RunExplicitTextControl(ProbeResult run, Dictionary<string, string> arguments,
        XDocument compilerXml, Assembly fixture, Type source, Type destination)
    {
        var item = new CaseResult { Name = "explicit-text-control", Expected = "resolved-without-generic-reference" };
        run.Cases.Add(item);
        try
        {
            item.SourceId = MemberId(source, "Return");
            item.DestinationId = MemberId(destination, "Return");
            var sourceXml = CompiledMember(compilerXml, item.SourceId);
            sourceXml.Element("summary").ReplaceNodes("Explicit text fallback.");
            var destinationXml = CompiledMember(compilerXml, item.DestinationId);
            destinationXml.Descendants("inheritdoc").Single().SetAttributeValue("cref", item.SourceId);
            var path = Path.Combine(arguments["work-directory"], "explicit-text-control.xml");
            WriteMembers(path, sourceXml, destinationXml);
            var node = Build(fixture, path).CreateNavigator().SelectSingleNode($"/doc/members/member[@name='{item.DestinationId}']/summary");
            Require(node?.Value.Trim() == "Explicit text fallback.", "Metadata-independent explicit text must still expand.");
            item.Passed = true;
            item.Diagnostic = "Explicit cref with plain summary is available.";
        }
        catch (Exception error) { item.Diagnostic = error.ToString(); }
    }

    private static void RunNoLocationControl(ProbeResult run, Assembly fixture)
    {
        var item = new CaseResult { Name = "missing-explicit-xml-path", Expected = "explicit-path-required-diagnostic" };
        run.Cases.Add(item);
        try
        {
            var options = new SwaggerXmlCommentsOptions();
            options.Assemblies.Add(fixture);
            XmlCommentsDocumentBuilder.CreateXPathDocument(options.Snapshot());
            item.Diagnostic = "Missing explicit XML path unexpectedly accepted.";
        }
        catch (InvalidOperationException error)
        {
            item.Diagnostic = error.Message;
            item.Passed = error.Message.Contains("has no file location; provide an explicit XML path or enable IgnoreMissingFiles.", StringComparison.Ordinal)
                && error.Message.Contains(fixture.FullName, StringComparison.Ordinal);
        }
    }

    private static System.Xml.XPath.XPathDocument Build(Assembly fixture, string path)
    {
        var options = new SwaggerXmlCommentsOptions { IgnoreMissingFiles = true };
        options.Assemblies.Add(fixture);
        options.XmlPaths.Add(path);
        return XmlCommentsDocumentBuilder.CreateXPathDocument(options.Snapshot());
    }

    private static string MemberId(Type owner, string name)
    {
        // 仅生成本 fixture 的简单签名；必须与 csc 真实 XML ID 精确匹配，包含方法泛型元数。
        if (name == "Value")
            return "P:" + owner.FullName + "." + name;
        var method = owner.GetMethod(name, Declared);
        var id = "M:" + owner.FullName + "." + name;
        if (method.IsGenericMethodDefinition)
            id += "``" + method.GetGenericArguments().Length;
        var parameters = method.GetParameters();
        if (parameters.Length > 0)
        {
            Require(parameters.All(parameter => parameter.ParameterType.IsGenericParameter && parameter.ParameterType.DeclaringMethod == null),
                "The fixture member ID builder only handles owner type parameter arguments.");
            id += "(" + string.Join(",", parameters.Select(parameter => "`" + parameter.ParameterType.GenericParameterPosition)) + ")";
        }
        return id;
    }

    private static XElement CompiledMember(XDocument document, string id) => new(document.Root.Element("members")
        .Elements("member").Single(member => (string)member.Attribute("name") == id));

    private static void WriteMembers(string path, XElement source, XElement destination) =>
        new XDocument(new XElement("doc", new XElement("members", source, destination))).Save(path);

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static Dictionary<string, string> ParseArguments(string[] args)
    {
        if (args.Length % 2 != 0)
            throw new ArgumentException("Arguments must be --name value pairs.");
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < args.Length; index += 2)
            result.Add(args[index].TrimStart('-'), args[index + 1]);
        foreach (var name in new[] { "mode", "fixture", "xml", "result", "work-directory", "compiler", "expected-metadata" })
            if (!result.ContainsKey(name))
                throw new ArgumentException("Missing argument --" + name);
        if (result["expected-metadata"] != "readable" && result["expected-metadata"] != "unavailable")
            throw new ArgumentException("--expected-metadata must be readable or unavailable.");
        return result;
    }

    internal sealed class ProbeResult
    {
        public int SchemaVersion { get; } = 1;
        public string Framework { get; set; }
        public string OperatingSystem { get; set; }
        public string Architecture { get; set; }
        public string Mode { get; set; }
        public string Compiler { get; set; }
        public string ExpectedMetadata { get; set; }
        public string FixtureXmlSha256 { get; set; }
        public string AssemblyIdentity { get; set; }
        public string AssemblyLocation { get; set; }
        public string ModulePath { get; set; }
        public Guid ModuleVersionId { get; set; }
        public bool MetadataReadable { get; set; }
        public string MetadataObservation { get; set; }
        public bool Passed { get; set; }
        public string FatalError { get; set; }
        public List<CaseResult> Cases { get; } = new();
    }

    internal sealed class CaseResult
    {
        public string Name { get; set; }
        public string Expected { get; set; }
        public string SourceId { get; set; }
        public string DestinationId { get; set; }
        public bool Passed { get; set; }
        public string Diagnostic { get; set; }
    }
}
