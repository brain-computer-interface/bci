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

- RMS spike detector: threshold at k·RMS (RMS estimated per block, both polarities),
  spike rate heat map, signal with spike marks, waveforms, raster plot; spike times
  save to / load from CSV.
- Emphasizer spike detector (Oprea, Zhang, Constandinou 2022, doi 10.1101/2022.06.23.497414):
  2nd-order Butterworth high-pass, emphasizer NEO / ASO / ED / MTEO (multiresolution
  Teager energy, k = 1, 3, 5 at 30 kHz as in Franke et al. 2010, scaled to the sampling
  rate), threshold at p times the
  moving mean or the median of medians of |ψ| over the preceding samples; the charts
  show the filtered signal. Same results window as RMS.
- FIR spike detector (Franke et al. 2010, doi 10.1007/s10827-009-0163-5), one template
  per channel: spikes found by the MTEO in the first seconds are aligned into a template,
  from which the optimal linear filter f = R⁻¹ξ / (ξᵀR⁻¹ξ) is computed; the threshold on
  its output minimizes misses plus false detections, the false ones counted from the
  output's negative peaks; channels whose spikes do not stand out of the noise get no
  filter. Same results window; the channel list shows each channel's SNR and threshold.
- Heat map modes: spike rate (whole recording or signal window), voltage at the slider
  position, first-spike latency in a network burst.
- Playback of the recording at 1/1000×–1× speed, 1 ms steps.
- Network burst detection (share of electrodes spiking within 10 ms bins).

Work in progress: filters, BRW export.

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
| `ControlsUI` | Shared UI controls, incl. the spike detector window (`SpikeDetectionView`) that every detector plugin fills with its own parameters |
| `SpikeDetectorRMS`, `SpikeDetectorEmphasizer`, `SpikeDetectorFIR` | Spike detector plugins |
| `BrainComputer.Tests` | Unit tests |

## License

GPL-3.0, see [LICENSE](LICENSE).
