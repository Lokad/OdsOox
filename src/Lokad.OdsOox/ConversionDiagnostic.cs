namespace Lokad.OdsOox;

/// <summary>How meaningful content outside the implemented profile is handled.</summary>
public enum UnsupportedContentHandling
{
    /// <summary>Report an error and fail at the first unsupported feature.</summary>
    Strict,
    /// <summary>Permit the documented omissions and report each one as a warning.</summary>
    AllowLossy
}

/// <summary>Immutable options for one spreadsheet conversion.</summary>
public sealed class SpreadsheetConversionOptions
{
    /// <summary>Creates options with an explicit policy for unsupported content.</summary>
    public SpreadsheetConversionOptions(UnsupportedContentHandling unsupportedContent)
        : this(unsupportedContent, NonSeekableInputHandling.Reject) { }

    /// <summary>Creates options with explicit unsupported-content and non-seekable input policies.</summary>
    public SpreadsheetConversionOptions(UnsupportedContentHandling unsupportedContent, NonSeekableInputHandling nonSeekableInput)
    {
        if (!Enum.IsDefined(unsupportedContent))
        {
            throw new ArgumentOutOfRangeException(nameof(unsupportedContent));
        }
        if (!Enum.IsDefined(nonSeekableInput)) { throw new ArgumentOutOfRangeException(nameof(nonSeekableInput)); }
        UnsupportedContent = unsupportedContent;
        NonSeekableInput = nonSeekableInput;
    }

    /// <summary>Gets the policy for unsupported content.</summary>
    public UnsupportedContentHandling UnsupportedContent { get; }

    /// <summary>Gets whether non-seekable input is rejected or buffered under the borrowed budget.</summary>
    public NonSeekableInputHandling NonSeekableInput { get; }
}

/// <summary>The consequence of a conversion diagnostic.</summary>
public enum ConversionDiagnosticSeverity
{
    /// <summary>A documented, explicitly permitted loss.</summary>
    Warning,
    /// <summary>A failure; the partial output must be discarded.</summary>
    Error
}

/// <summary>Stable diagnostic identifiers, independent of message wording.</summary>
public enum ConversionDiagnosticCode
{
    /// <summary>A host memory reservation was refused.</summary>
    MemoryRefused,
    /// <summary>The input stream or package feature is not supported.</summary>
    UnsupportedInput,
    /// <summary>The ODF version is outside the implemented profile.</summary>
    UnsupportedVersion,
    /// <summary>Meaningful content is outside the implemented profile.</summary>
    UnsupportedContent,
    /// <summary>The ZIP package, mimetype or manifest is invalid.</summary>
    InvalidPackage,
    /// <summary>A manifest reference is missing or ambiguous.</summary>
    InvalidPartReference,
    /// <summary>The package is encrypted and cannot be converted.</summary>
    EncryptedPackage,
    /// <summary>An XML part is malformed or uses a prohibited DTD.</summary>
    InvalidXml,
    /// <summary>A sheet name is invalid or duplicated.</summary>
    InvalidSheetName,
    /// <summary>A cell value or document structure is invalid.</summary>
    InvalidContent,
    /// <summary>The document exceeds a target file-format bound.</summary>
    FormatLimit
}

/// <summary>A small immutable diagnostic delivered synchronously to the caller.</summary>
/// <param name="Code">Stable diagnostic identifier.</param>
/// <param name="Severity">Whether conversion fails or a permitted loss occurs.</param>
/// <param name="Message">Human-readable explanation, without source payloads.</param>
/// <param name="Part">Package part, or an empty string for the package/stream boundary.</param>
/// <param name="Sheet">Sheet name when available.</param>
/// <param name="Cell">A1 address when available.</param>
public sealed record ConversionDiagnostic(ConversionDiagnosticCode Code,
    ConversionDiagnosticSeverity Severity, string Message, string Part, string? Sheet, string? Cell);

/// <summary>A borrowed sink for streaming diagnostics; no diagnostic list is retained by the converter.</summary>
/// <remarks>
/// Calls are sequential within one conversion. The caller owns any retained diagnostics and their
/// storage. A sink shared by independent conversions must serialize its own state.
/// </remarks>
public interface IConversionDiagnosticSink
{
    /// <summary>Receives one immutable diagnostic before a loss or failure is reported.</summary>
    void Report(ConversionDiagnostic diagnostic);
}

/// <summary>Distinguishes conversion failures from cancellation, I/O errors and actual out-of-memory errors.</summary>
public enum ConversionFailure
{
    /// <summary>Invalid package, XML, identity or value.</summary>
    InvalidInput,
    /// <summary>Unsupported input capability, version, encryption or target format bound.</summary>
    UnsupportedInput,
    /// <summary>A meaningful feature is outside the strict support profile.</summary>
    UnsupportedContent,
    /// <summary>The borrowed host budget refused admission.</summary>
    ResourceLimit
}

/// <summary>A diagnosed conversion failure. The caller must discard partial output.</summary>
public sealed class ConversionException : Exception
{
    internal ConversionException(ConversionFailure failure, ConversionDiagnostic diagnostic)
        : base(diagnostic.Message)
    {
        Failure = failure;
        Diagnostic = diagnostic;
    }

    /// <summary>Gets the failure category.</summary>
    public ConversionFailure Failure { get; }

    /// <summary>Gets the error already reported to the caller's sink.</summary>
    public ConversionDiagnostic Diagnostic { get; }
}
