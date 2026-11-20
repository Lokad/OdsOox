# Changelog

## 0.1.0-dev — unreleased

- Managed, dependency-free ODS → XLSX and ODT → DOCX converters for .NET 10 and .NET 11,
  with borrowed streams, cooperative memory admission, cancellation and explicit loss diagnostics.
- Spreadsheet support includes typed values, styles, rich text, formulas/scoped names,
  merges, printing/views, sheet/cell protection, PNG/JPEG/SVG pictures, notes, validation, filters,
  conditional styles and properties.
- Compatible calculation settings retain formulas; literal and wildcard matching share the
  criteria/lookup compiler, including conditional averages and up to 127 criteria pairs.
  Active wildcards require a REGEXTEST-capable consumer.
- DATE and TIME arguments retain sibling parenthesized expressions and their live operands.
- DAYS keeps live operands, fractional numeric serials and Gregorian text dates.
- Spreadsheet polygons/polylines retain scalable editable paths, inherited stroke joins and caps.
- Regular polygons and stars retain signed sharpness as normalized, editable freeform contours.
- SUMPRODUCT retains typed arrays, dimensions, scalar broadcasting and live argument dependencies.
- Number formats support nine more regions, including es-MX, ja-JP and pt-BR.
- Editable charts retain live worksheet ranges, including clustered, stacked and percentage
  bars and columns, areas, straight lines, scatter plots, radar charts, pies and doughnuts. Two-dimensional
  bubbles also retain editable X, Y and area ranges. Supported chart data labels retain live captions,
  separators, positions and per-point overrides.
- Settings-loss diagnostics identify each omitted key or registry without exposing scalar values.
- Document settings retain independent font-embedding and common-system-font policies for editor saves.
- Enabled Writer page-start spacing uses the compatible Word layout, with diagnostics for mode 15 conflicts.
- Embedded document fonts retain original static TrueType/CFF bytes and native family/variant bindings.
- Raster/SVG copying and XML lookahead admission handle fragmented asynchronous input reads.
- Workbook settings preserve independent read-only recommendations and compatible legacy
  password-to-modify verifiers, with explicit loss diagnostics for other verifier forms.
- Embedded workbook windows retain aligned cell ranges on the first active sheet; partial crops
  and unspecified geometry require explicit loss permission.
- Document support includes paragraphs/styles, lists, tables, navigation, pictures, headings,
  sections, headers/footers, notes, comments, fields, properties, variables/sequences and tables of contents.
- SVG images retain encoded bytes and authored raster alternatives through native SVG bindings;
  conversion does not rasterize them.
- Complete producer theme palettes retain names and twelve RGB roles in linked native theme parts.
- Authored fixtures, independent semantic checks, reference comparisons, benchmark tooling
  and isolated local-package verification cover the declared profiles.
- Broader format coverage, reference package equality and visual parity remain incomplete.
  See the support profiles linked from [README](README.md).
