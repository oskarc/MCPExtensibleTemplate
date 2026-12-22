using System.Text.Json;
using System.Text.RegularExpressions;
using Corvus.Text.Json;
using Corvus.Text.Json.RuntimeEvaluator;
using Corvus.Text.Json.Validator;
using JsonElement = System.Text.Json.JsonElement;
using JsonSchema = Corvus.Text.Json.Validator.JsonSchema;
using JsonSerializer = System.Text.Json.JsonSerializer;
using JsonValueKind = System.Text.Json.JsonValueKind;

namespace McpServerTemplate.Infrastructure.Frame;

/// <summary>
/// Checks a tool call's arguments against the shape the tool declares, before the tool runs
/// (contract-003 · G-6): no names the tool does not declare, values that fit its schema, strings
/// within the policy's length, numbers that are numbers.
///
/// It checks shape, not meaning. A tool that accepts any whole number as an id gets any whole
/// number; whether that id makes sense is the provider's to decide.
/// </summary>
public sealed class ArgumentGuard
{
    private const string Draft = "https://json-schema.org/draft/2020-12/schema";

    /// <summary>What the library reports for a value that failed further down, where it says why.</summary>
    private const string FailedFurtherDown = "The value was expected to match the subschema.";

    /// <summary>
    /// Nothing is read from disk or the network, whatever a schema refers to; no code is generated while the server runs;
    /// and a pattern has half a second for a value, so no value can hold a thread.
    /// </summary>
    private static readonly JsonSchema.Options SchemaOptions = new(
        allowFileSystemAndHttpResolution: false,
        defaultDialect: JsonSchemaDialect.Draft202012,
        codeGeneration: JsonSchemaCodeGeneration.Disabled,
        regexMatchTimeout: TimeSpan.FromMilliseconds(500));

    /// <summary>
    /// The draft's own schema, made strict. A validator ignores a keyword it does not know, as the draft says it must, so
    /// "maxLenght" would limit nothing and say nothing. Here an unknown keyword is a fault at every depth: the draft's
    /// schema refers to itself through the dynamic anchor "meta", which this one takes over. So are the keywords older
    /// drafts had and this one ignores, and a format it does not define. A name starting "x-" is an extension, and is let be.
    /// </summary>
    private static readonly JsonSchema StrictDraft = JsonSchema.FromText(
        $$"""
        {
          "$schema": "{{Draft}}",
          "$id": "urn:mcp:strict-draft",
          "$dynamicAnchor": "meta",
          "$ref": "{{Draft}}",
          "properties": {
            "$schema": { "const": "{{Draft}}" },
            "format": {
              "enum": [
                "date-time", "date", "time", "duration", "email", "idn-email", "hostname", "idn-hostname", "ipv4", "ipv6",
                "uri", "uri-reference", "iri", "iri-reference", "uuid", "uri-template", "json-pointer",
                "relative-json-pointer", "regex"
              ]
            },
            "dependencies": false,
            "$recursiveAnchor": false,
            "$recursiveRef": false
          },
          "patternProperties": { "^x-": true },
          "unevaluatedProperties": false
        }
        """,
        "urn:mcp:strict-draft",
        SchemaOptions);

    private readonly JsonSchema _schema;
    private readonly IReadOnlySet<string> _declared;
    private readonly IReadOnlySet<string> _numeric;
    private readonly int _maxStringLength;

    private ArgumentGuard(JsonSchema schema, IReadOnlySet<string> declared, IReadOnlySet<string> numeric, int maxStringLength)
    {
        _schema = schema;
        _declared = declared;
        _numeric = numeric;
        _maxStringLength = maxStringLength;
    }

    /// <summary>contract-006 · G-7 — whether the tool's input schema declares an argument of this name.</summary>
    public bool Declares(string name) => _declared.Contains(name);

    /// <summary>
    /// Builds the guard from a tool's declared input schema. A schema that would not be enforced as it is written is
    /// refused: a keyword the draft does not have, a value a keyword does not take, a pattern that is not one, or a
    /// reference to something outside the schema.
    /// </summary>
    /// <exception cref="ConfigurationException">The schema cannot be enforced; the message says where and why.</exception>
    public static ArgumentGuard For(JsonElement inputSchema, int maxStringLength)
    {
        var schema = Compile(inputSchema.GetRawText());

        var declared = new HashSet<string>(StringComparer.Ordinal);
        var numeric = new HashSet<string>(StringComparer.Ordinal);
        if (inputSchema.TryGetProperty("properties", out var properties) && properties.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in properties.EnumerateObject())
            {
                declared.Add(property.Name);
                if (property.Value.ValueKind == JsonValueKind.Object && property.Value.TryGetProperty("type", out var type) && DeclaresNumber(type))
                {
                    numeric.Add(property.Name);
                }
            }
        }

        return new ArgumentGuard(schema, declared, numeric, maxStringLength);
    }

    private static JsonSchema Compile(string schema)
    {
        using var faults = JsonSchemaResultsCollector.Create(JsonSchemaResultsLevel.Detailed);
        if (!StrictDraft.Validate(schema, faults))
        {
            // The first is the deepest: the place itself, before everything that holds it.
            foreach (var fault in faults.EnumerateResults())
            {
                if (!fault.IsMatch)
                {
                    throw new ConfigurationException(
                        $"'{fault.GetDocumentEvaluationLocationText()}' is not a keyword of JSON Schema 2020-12, or has a value the keyword does not take");
                }
            }

            throw new ConfigurationException("it is not a JSON Schema 2020-12 schema");
        }

        try
        {
            // A name of its own per schema: the library keeps compiled schemas by name, and each tool's is its own document.
            return JsonSchema.FromText(schema, $"urn:mcp:tool-input:{Guid.NewGuid():N}", SchemaOptions);
        }
        catch (JsonSchemaCompilationException ex)
        {
            throw new ConfigurationException(ex.Message, ex);
        }
    }

    /// <summary>
    /// Returns a refusal, or null when the arguments fit.
    ///
    /// contract-005 · G-17 round 2 (SEC-R2-03) — an argument's name, and a place in the arguments the schema names, are the
    /// caller's to write, and each refusal is logged: each is made safe for a log line and cut (LogSafe.Text), as the reply.
    /// Round 3 (SEC-R3-04) — escaped, not stripped, and once (SafeText): the reply and the line name what was sent.
    /// </summary>
    public Refusal? Check(IDictionary<string, JsonElement>? arguments)
    {
        arguments ??= new Dictionary<string, JsonElement>();

        var undeclared = arguments.Keys.Where(k => !_declared.Contains(k)).Order(StringComparer.Ordinal).ToArray();
        if (undeclared.Length > 0)
        {
            return Refusal.Of(
                "extraneous-argument",
                "malicious_extraneous",
                SafeText.Line($"The tool does not declare {string.Join(", ", undeclared)}. Send only the arguments in its input schema."));
        }

        ReadOnlyMemory<byte> document;
        try
        {
            document = JsonSerializer.SerializeToUtf8Bytes(arguments, ArgumentJson.Default.IDictionaryStringJsonElement);
        }
        catch (System.Text.Json.JsonException)
        {
            // JSON can carry half of a surrogate pair ("\ud800"), which is no character, and reading it as text throws.
            return Refusal.Of(
                "argument-schema",
                "input_validation_fail",
                SafeText.Of("An argument holds text that is not valid Unicode."));
        }

        foreach (var (name, value) in arguments)
        {
            if (value.ValueKind == JsonValueKind.String && value.GetString()!.Length > _maxStringLength)
            {
                return Refusal.Of(
                    "argument-length",
                    "input_validation_fail",
                    SafeText.Line($"The argument '{name}' is longer than the {_maxStringLength} characters this tool accepts."));
            }

            // JSON cannot carry NaN or infinity, but a string can, and the SDK's number binding
            // accepts "NaN" for a double; a coordinate of NaN then passes every range check.
            if (value.ValueKind == JsonValueKind.String &&
                _numeric.Contains(name) &&
                !double.IsFinite(double.TryParse(value.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : double.NaN))
            {
                return Refusal.Of(
                    "not-a-number",
                    "input_validation_fail",
                    SafeText.Line($"The argument '{name}' must be a finite number."));
            }
        }

        using var results = JsonSchemaResultsCollector.Create(JsonSchemaResultsLevel.Detailed);
        try
        {
            if (_schema.Validate(document, results))
            {
                return null;
            }
        }
        catch (RegexMatchTimeoutException)
        {
            // A value the pattern could not be tried on in time has not been shown to fit.
            return Refusal.Of(
                "argument-schema",
                "input_validation_fail",
                SafeText.Of("An argument could not be checked against the pattern in the tool's input schema in time. Send a shorter or simpler value."));
        }

        return Refusal.Of(
            "argument-schema",
            "input_validation_fail",
            SafeText.Line($"The arguments do not match the tool's input schema: {SafeText.Join("; ", Reasons(results))}."));
    }

    /// <summary>The first three places that did not fit, each with why.</summary>
    private static List<SafeText> Reasons(JsonSchemaResultsCollector results)
    {
        var reasons = new List<SafeText>();
        foreach (var result in results.EnumerateResults())
        {
            var message = result.IsMatch ? "" : result.GetMessageText();
            if (message.Length > 0 && message != FailedFurtherDown)
            {
                reasons.Add(SafeText.Value($"{result.GetDocumentEvaluationLocationText()}: {message}"));
                if (reasons.Count == 3)
                {
                    break;
                }
            }
        }

        return reasons;
    }

    private static bool DeclaresNumber(JsonElement type) => type.ValueKind switch
    {
        JsonValueKind.String => type.GetString() is "number" or "integer",
        JsonValueKind.Array => type.EnumerateArray().Any(t => t.GetString() is "number" or "integer"),
        _ => false,
    };
}

[System.Text.Json.Serialization.JsonSerializable(typeof(IDictionary<string, JsonElement>))]
internal sealed partial class ArgumentJson : System.Text.Json.Serialization.JsonSerializerContext;
