using Veyra.Content.Safety;

namespace Veyra.Content;

/// <summary>
/// Diagnostic codes allocated to content reading, parsing, encoding, archive validation, and
/// line-ending checks.
/// </summary>
public static class ContentDiagnosticCodes
{
    /// <summary>Invalid UTF-8 byte sequence in a content text file.</summary>
    public const string EncodingInvalidUtf8 = "VY1001";

    /// <summary>UTF-8 byte order mark (BOM) is forbidden in content text files.</summary>
    public const string EncodingBomForbidden = "VY1002";

    /// <summary>Invalid relative content path (characters, empty segment, backslash, or trailing slash).</summary>
    public const string PathInvalid = "VY1003";

    /// <summary>Relative path contains a traversal segment (<c>.</c> or <c>..</c>).</summary>
    public const string PathTraversal = "VY1004";

    /// <summary>Path is absolute or rooted (leading slash, drive letter, or UNC prefix).</summary>
    public const string PathAbsolute = "VY1005";

    /// <summary>Path contains a reserved Windows device name (CON, PRN, AUX, NUL, COM1-9, LPT1-9).</summary>
    public const string PathDeviceName = "VY1006";

    /// <summary>Archive is malformed or cannot be read as a valid ZIP (.veyrapack) file.</summary>
    public const string ArchiveInvalid = "VY1007";

    /// <summary>Archive exceeds the maximum permitted number of entries.</summary>
    public const string ArchiveEntryLimitExceeded = "VY1008";

    /// <summary>Archive entry or total pack uncompressed size exceeds the permitted limit.</summary>
    public const string ArchiveSizeLimitExceeded = "VY1009";

    /// <summary>Archive entry compression ratio exceeds the permitted limit.</summary>
    public const string ArchiveCompressionRatioExceeded = "VY1010";

    /// <summary>Archive entry is a symbolic link, which is forbidden.</summary>
    public const string ArchiveSymlinkForbidden = "VY1011";

    /// <summary>Archive contains duplicate normalized file paths.</summary>
    public const string ArchiveDuplicateEntry = "VY1012";

    /// <summary>Content file exceeds the configured maximum byte size.</summary>
    public const string FileSizeLimitExceeded = "VY1013";

    /// <summary>Malformed YAML syntax reported by the parser.</summary>
    public const string YamlSyntaxError = "VY1020";

    /// <summary>YAML file contains more than one document.</summary>
    public const string YamlMultipleDocuments = "VY1021";

    /// <summary>YAML file is empty or contains no document root node.</summary>
    public const string YamlEmptyDocument = "VY1022";

    /// <summary>YAML anchor (<c>&amp;name</c>) is forbidden in the restricted profile.</summary>
    public const string YamlAnchorForbidden = "VY1023";

    /// <summary>YAML alias (<c>*name</c>) is forbidden in the restricted profile.</summary>
    public const string YamlAliasForbidden = "VY1024";

    /// <summary>YAML merge key (<c>&lt;&lt;</c> or <c>!!merge</c>) is forbidden in the restricted profile.</summary>
    public const string YamlMergeKeyForbidden = "VY1025";

    /// <summary>Explicit YAML tag (<c>!tag</c> or <c>!!type</c>) is forbidden in the restricted profile.</summary>
    public const string YamlExplicitTagForbidden = "VY1026";

    /// <summary>YAML mapping contains a duplicate key.</summary>
    public const string YamlDuplicateKey = "VY1027";

    /// <summary>YAML mapping contains a non-scalar (mapping or sequence) key.</summary>
    public const string YamlNonScalarKey = "VY1028";

    /// <summary>YAML nesting depth exceeds the configured limit.</summary>
    public const string YamlDepthLimitExceeded = "VY1029";

    /// <summary>YAML total node count exceeds the configured limit.</summary>
    public const string YamlNodeLimitExceeded = "VY1030";

    /// <summary>YAML scalar length exceeds the configured limit.</summary>
    public const string YamlScalarLengthExceeded = "VY1031";

    /// <summary>Unexpected event encountered in the YAML parser event stream.</summary>
    public const string YamlUnexpectedEvent = "VY1032";

    /// <summary>Carriage return byte (0x0D) is forbidden in content text files (content-packs.md §2).</summary>
    public const string LineEndingCrForbidden = "VY1405";

    /// <summary>A required field is missing, has the wrong type or an invalid value.</summary>
    public const string SchemaViolation = "VY1100";

    /// <summary>An unknown content kind or API version.</summary>
    public const string UnknownKind = "VY1101";

    /// <summary>A reference to a file or content ID that does not exist.</summary>
    public const string ReferenceNotFound = "VY1102";

    /// <summary>The pack manifest is invalid (identifier, version).</summary>
    public const string ManifestInvalid = "VY1400";

    /// <summary>A dataset lacks required provenance (DS-1).</summary>
    public const string DatasetProvenanceMissing = "VY1420";

    /// <summary>A dataset file does not match its declared columns or contains invalid cells.</summary>
    public const string DatasetShapeInvalid = "VY1421";

    /// <summary>Dataset weights are not finite, non-negative and not all zero (DS-6).</summary>
    public const string DatasetWeightsInvalid = "VY1422";

    /// <summary>A banned placeholder word was found in content (AR-8).</summary>
    public const string PlaceholderVocabulary = "VY1430";

    /// <summary>Two items of one kind share an identifier.</summary>
    public const string DuplicateId = "VY1103";

    /// <summary>A template is malformed.</summary>
    public const string TemplateInvalid = "VY1104";

    /// <summary>An unknown activity identifier in a scenario step.</summary>
    public const string UnknownActivity = "VY1201";

    /// <summary>An activity parameter fails its schema.</summary>
    public const string ActivityParameterInvalid = "VY1202";

    /// <summary>An unknown binding, step or parameter reference.</summary>
    public const string UnknownReference = "VY1210";

    /// <summary>A selector refers to an unknown attribute.</summary>
    public const string UnknownAttribute = "VY1211";

    /// <summary>An unknown ATT&amp;CK technique for the pinned release.</summary>
    public const string UnknownTechnique = "VY1220";

    /// <summary>A revoked or deprecated ATT&amp;CK technique.</summary>
    public const string RevokedTechnique = "VY1221";

    /// <summary>A timeline cycle or a goto to an unknown step.</summary>
    public const string TimelineCycle = "VY1230";

    /// <summary>An expectation names a source that no step's actions can produce.</summary>
    public const string ExpectationSourceImpossible = "VY1240";

    /// <summary>A question references a missing answer, or an answer is never asked.</summary>
    public const string QuestionAnswerMismatch = "VY1250";

    /// <summary>The scenario declares no benign twin and no family exemption.</summary>
    public const string NoBenignTwin = "VY1260";

    /// <summary>A template refers to an unknown path.</summary>
    public const string TemplateUnknownPath = "VY1270";

    /// <summary>An address outside the private and documentation ranges (safety lint).</summary>
    public const string AddressNotSynthetic = SafetyCodes.PublicAddress;

    /// <summary>A public name outside the synthetic namespaces (safety lint).</summary>
    public const string NameNotSynthetic = SafetyCodes.Domain;

    /// <summary>The run window ends after a catalog horizon plus 90 days.</summary>
    public const string CatalogHorizonExceeded = "VY2101";
}
