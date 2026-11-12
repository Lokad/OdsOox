# C# conventions

- Use file-scoped namespaces, four-space indentation, PascalCase public types/members and
  camelCase parameters/locals. Enable nullable analysis and treat warnings as errors.
- Require explicit method and constructor arguments; do not add default parameter values.
  Add a purposeful overload only when a common usage warrants it.
- Prefer non-nullable designs. Nullable values represent actual absence. Avoid null-forgiving
  operators and redundant guards for internal non-nullable values; validate external input.
- Use precise domain types where they prevent mistakes, without wrapping every primitive.
  Parse/TryParse boundaries establish invariants for downstream code.
- Implement expected-failure Parse-style methods through non-throwing Try-style methods,
  not by catching exceptions in the normal successful path.
- Use IReadOnlyList/IReadOnlyDictionary for read-only collection contracts and define ownership
  of mutable inputs. Use immutable collections only where persistent updates justify them.
- Use System.Text.Json for new JSON tooling and manifests.
- Make a single-caller helper a local function when that improves locality.
- Document public contracts and all abstract/interface implementation semantics.
- Identify ownership, cancellation and completion before adding synchronization. Await I/O
  without sync-over-async or Task.Run around ordinary conversion work.
- Update in-repository callers with API changes. For published APIs, assess compatibility
  explicitly; avoid speculative compatibility layers.
- Do not add InternalsVisibleTo in project files. Prefer public behavioral tests.
- Keep implementation paths shared between synchronous availability and genuinely asynchronous
  I/O where practical; avoid duplicate conversion engines and broad abstractions without users.
