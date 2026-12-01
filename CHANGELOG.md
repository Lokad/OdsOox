# Changelog

## 0.1.0-dev — unreleased

Managed, dependency-free ODS → XLSX and ODT → DOCX converters for .NET 10 and .NET 11.
Both borrow streams and a memory budget, support cancellation, and report omitted
settings by key or registry without exposing scalar values. See the [conversion contract](docs/memory.md).

- [Spreadsheets](docs/spreadsheets.md) preserve typed values, styles, rich text,
  merges, validation, filters, conditional styles, protection, printing and saved views.
  Localized number formats include Japanese era dates. Read-only recommendations
  and compatible legacy modify verifiers stay independent. Embedded cell windows
  default missing or zero dimensions, snap partial cells with a warning and
  require loss permission for unknown geometry.
- [Formulas and scoped names](docs/spreadsheets.md#formulas-and-names) retain live operands
  within supported calculation settings. Coverage includes `DATE`, `TIME` and
  `DAYS`, typed arrays with scalar broadcasting in `SUMPRODUCT`, and up to 127
  criteria pairs in supported functions. Active wildcards require `REGEXTEST`
  support in the spreadsheet editor.
- [Editable charts](docs/spreadsheets.md#charts) retain live worksheet ranges for bars,
  columns, areas, lines, scatter, radar, pies, doughnuts and 2-D bubbles. Bars and
  columns support clustered, stacked and percentage grouping. They and supported
  primary-axis column-and-line combinations retain hierarchical categories.
  Supported data labels retain linked values, captions, separators, positions
  and point overrides.
- [Documents](docs/documents.md) preserve paragraph and list formatting, headings,
  tables, navigation, sections, headers and footers, notes, comments, fields,
  variables and indexes. Supported [tracked changes](docs/documents.md#tracked-changes)
  remain editable. Embedded static TrueType and CFF fonts retain their bytes and
  family bindings. Font-embedding preferences stay independent, and incompatible
  page-start spacing settings are diagnosed.
- [Spreadsheet drawings](docs/spreadsheets.md#shapes-and-groups) retain editable
  polygon, polyline and star paths, including supported joins, caps and signed
  sharpness. Both converters preserve encoded PNG/JPEG/SVG bytes and native SVG
  bindings with supported authored raster alternatives. Both map
  [document properties and complete theme palettes](docs/properties.md).

Strict conversion rejects unsupported content. Lossy conversion reports omissions,
which can include entire unsupported subtrees. Reference packages and editor
rendering can differ. The build pins the prerelease .NET 11 RC3 SDK
`11.0.100-rc.3.26522.148`. See [delivery checks](docs/qualification.md) and
[reference evidence](docs/conversion-baseline.md).
