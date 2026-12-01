# bci

Desktop tool for viewing and analysing high-density microelectrode array (HD-MEA)
recordings of neuronal cultures, in 3Brain BRW (HDF5) format.

## Features

- Opens BRW recordings of any size: only metadata is loaded, raw samples are read
  from the file on demand.
- Heat map of all electrodes at a selected time point, with a timeline slider.
- Click electrodes on the heat map to plot their signals.
- Spike detector plugins: any DLL next to the executable that implements
  `NeuroInterfaces.IDetectedSpikes` is loaded and listed under *Analysis → Spikes detection*.

Work in progress: spike detectors (RMS, Emphasizer), filters, BRW export.

## Requirements

- Windows, .NET 8 SDK

## Build and run

```
dotnet build BrainComputer/BrainComputer/BrainComputer.sln
dotnet run --project BrainComputer/BrainComputer/BrainComputer.csproj
```

Build output goes to `BrainComputer/bin/`.

## Tests

```
dotnet test BrainComputer/BrainComputer/BrainComputer.sln
```

Tests generate small synthetic BRW files, so no real recordings are needed.

## Project layout

| Project | Purpose |
|---|---|
| `BrainComputer` | WinForms application, BRW import |
| `NeuroInterfaces` | Plugin contracts (`IBrainRawData`, `IDetectedSpikes`, ...) |
| `ControlsUI` | Shared UI controls |
| `SpikeDetectorRMS`, `SpikeDetectorEmphasizer` | Spike detector plugins |
| `BrainComputer.Tests` | Unit tests |

## License

GPL-3.0, see [LICENSE](LICENSE).
