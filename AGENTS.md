# Lokad.OdsOox

A standalone, safe managed .NET converter from ODS to XLSX and ODT to DOCX.
Start with ODS; implement one production path for each document family.

- Read docs/csharp.md, docs/memory.md and docs/conversion-baseline.md before relevant work.
- Keep runtime code dependency-free beyond .NET framework libraries. No unsafe code, P/Invoke,
  COM, installed Office/LibreOffice dependency, external processes or network access.
  Reference converters, validators and benchmark tooling are development-only.
- Use streams, cooperative CancellationToken cancellation and borrowed library-local memory
  contracts. No fuel/gas counters, cumulative allocation quotas or copied host governors.
- Keep .NET 10 and .NET 11 supported. global.json pins the build SDK; .NET 11 is the primary
  performance target. The current SDK pin is a prerelease and must be reported as such.
- Public APIs describe conversion, ownership and diagnostics; do not expose engine internals
  or an application framework. No placeholder conversion API that returns apparent success.
- PLAN.md and artifacts/, external/, tmp/ are ignored local material. Keep all project files
  project-centric, with no private repository details or application-specific integration.
- Distinguish reference byte equality, normalized package equality, semantic fidelity and
  visual evidence. Never hide content loss under a metadata exception.
- Use focused tests during development. At a delivery boundary: locked restore, Release
  build/test on both frameworks, pack, and tools/verify-package.ps1.
- Only src/Lokad.OdsOox produces NuGet packages, in artifacts/nuget/. Keep packages local
  until publication is explicitly requested. Do not create a remote or tag for scaffolding.
