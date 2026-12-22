# dutchman-export-solidworks

Exports the feature history of a SolidWorks part or assembly to a SolidCraft command script, from inside SolidWorks. It is a Dutchman
`cad-exporter` module and the sibling of [dutchman-export-inventor](https://github.com/dutchman-cad/dutchman-export-inventor)
and [dutchman-export-fusion](https://github.com/dutchman-cad/dutchman-export-fusion).

It reads the features below and leaves out every other one by name, with the reason. The plan is in
[issue 1](https://github.com/dutchman-cad/dutchman-export-solidworks/issues/1).

## Parts

| Path | What it is |
|---|---|
| `addin/core/` | Pure logic: units (m to mm, radians to degrees), JSON, the timeline, parameters, and the translation of each feature. Compiles without SolidWorks. |
| `addin/solidworks/` | Reads the open part through SolidWorks' API. Builds only where SolidWorks is installed. |
| `addin/button/` | The add-in: the button, the progress window, and what happens after a press. |
| `addin/batch/` | `dutchman-export-solidworks-batch.exe`: attaches to the running SolidWorks and writes the open part's model. |
| `addin/tests/` | Unit tests for `addin/core` (a small runner, no test framework). |
| `model-schema/model.schema.json` | The neutral model (`dutchman-export.model/1`), shared with the other exporters. |
| `crates/solidcraft-emit` | Model JSON to SolidCraft script. Shared with the other exporters, unchanged. |
| `crates/dutchman-export-solidworks` | The module program (`info`, `install-addin`, `open-docs`, `emit`, `build`, `validate`). |

## Install

Close SolidWorks, open PowerShell with "Run as administrator", and run:

```
powershell -ExecutionPolicy Bypass -File scripts/install.ps1
```

It compiles the add-in against the SolidWorks on this computer, copies it to `Program Files\Dutchman\export-solidworks`, and
adds it to SolidWorks' list of add-ins. A failed install says why and keeps an earlier version. `-Uninstall` removes it.

## Use

Open a part or an assembly and press **Export to SolidCraft** on the Dutchman tab. Choose where to save. The add-in writes the model and the
script. With SolidCraft installed, it also builds the design. Then it compares every body with SolidWorks.

Without the add-in, run this while the part is open in SolidWorks. An assembly works the same way:

```
dutchman-export-solidworks-batch.exe OUT-BASE
```

It writes `OUT-BASE.model.json`, or the next free name such as `OUT-BASE (2).model.json`. It only reads: it never starts
or quits SolidWorks, and never opens, changes, saves, or closes a document. To read what a feature picked, SolidWorks rolls
the part back for a moment and then forward again. SolidWorks can then ask to save the part, although nothing changed.

## What is covered today

- **Name and units**: the document's name, its active configuration, and the units it shows. The model itself is always in
  millimeters and degrees.
- **Features**: every feature in tree order. A sketch stands just before the first feature that uses it. A feature that is
  not translated is marked `unsupported` with SolidWorks' own type name and the reason. Suppressed features and features
  after the rollback bar are listed and marked as not part of the shape.
- **Bodies**: the volume, area, and center of every solid body, so that `validate` can compare them.
- **Parameters**: the dimensions that drive the part, and global variables that are a plain number with or without a unit.
  A warning names each one it leaves out: dimensions that only measure, and global variables with a formula.

| Feature | What is translated | What is left out, among others |
|---|---|---|
| Sketches | Lines, arcs, circles, and points, with construction marked | Splines, ellipses, text, and 3D sketches |
| Extrudes | Bosses and cuts: to a depth, through all (cuts only), from the middle, and both ways. A draft and picked bodies work too | Thin walls, picked contours, another start than the sketch plane, a picked direction, and "up to" ends |
| Revolves | One full turn around a sketch line, a reference axis, or a straight edge | Part of a turn |
| Fillets | A constant radius on picked edges, also one for each edge | Variable radius, face fillets, and setbacks |
| Chamfers | Two equal sides on picked edges | Unequal sides, and corners |
| Holes | Hole Wizard: plain, counterbored, and countersunk. They end at a depth or go through all | The thread, holes on a curved face, and other ends |
| Patterns | Linear in one or two directions, and circular, of extrudes, revolves, and holes | Mirrors, patterns of bodies, and patterns that skip copies |
| Shells | One thickness, inward, with open faces | Outward, and several thicknesses |
| Sweeps | A sketch along a smooth path in another sketch | Guide curves, twists, helixes, and sharp corners |
| Lofts | Between two sketches | More sections, guide curves, and end conditions |
| Assemblies | Every part once, and each copy at its place, with subassemblies | Mates, flexible subassemblies, assembly features, and components that are not loaded |
| Sheet metal | The base flange, one upright flange along a whole edge, and rounded corners | Hems, flanges on several edges, corner reliefs, and slanted flanges |

Folders, the origin, and the built-in planes are not features. The program prints each one it passed over.

If a part has several configurations, only the active one is exported, and a warning names it.

## Build and test

Pure logic (any computer with the .NET SDK, and in CI on `windows-latest`):

```
dotnet run --project addin/tests/DutchmanExport.Tests.csproj
```

The exporter (only where SolidWorks is installed; it uses the C# compiler that is part of Windows). Start SolidWorks first,
or pass `-SolidWorksPath` with the folder that holds `SLDWORKS.exe`:

```
powershell -ExecutionPolicy Bypass -File addin/build.ps1        # writes addin/out
powershell -ExecutionPolicy Bypass -File addin/build.ps1 -Test  # unit tests with Windows' own compiler
```

The module program:

```
cargo fmt --all -- --check
cargo clippy --workspace --all-targets -- -D warnings
cargo test --workspace
```

Set `SOLIDCRAFT_CLI` to a `solidcraft-cli` binary to also check that each emitted script builds to the model's mass
properties.

Which SolidWorks versions have been tried is in [docs/solidworks-versions.md](docs/solidworks-versions.md).

## License

Apache-2.0. See `LICENSE`.
