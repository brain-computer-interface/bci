# bci

[![DOI](https://zenodo.org/badge/DOI/10.5281/zenodo.25728336.svg)](https://doi.org/10.5281/zenodo.25728336)

<img src="BrainComputer/logo.png" alt="Brain-Computer Interface logo" width="200">

Desktop tool for viewing and analysing high-density microelectrode array (HD-MEA)
recordings of neuronal cultures, in 3Brain BRW (HDF5), NWB 2.x and EDF/BDF formats, and a
simulated culture to run closed-loop experiments on (Pong, responsive stimulation against
seizures) before they are run on living neurons.

![Pong on a simulated culture](docs/images/pong.png)

*Pong on a simulated culture (see [Culture training](#culture-training-simulator-work-in-progress)).
**A** The ball's height is told to the culture through 8 sensory electrodes; spikes above
them move the paddle up, below them down. **B** 30 s of play with stimulus avoidance: the
ball's pulses go on quickly until the culture moves the paddle towards the ball, then pause.
Most balls are missed; the vertical stripes in the raster are network bursts. **C** Over 6 h
on 16 cultures, avoidance hits more often than a yoked control given the very same pulses
(blue), but in open-loop probes after each block, with the same ball for every culture, the
difference is gone (orange): the gain comes from the loop itself, not from anything the
culture learnt. Drawn by [docs/figures/pong.py](docs/figures/pong.py) from
`Experiments figure-pong` and `pong-ka-probe`.*

## About the project

An HD-MEA records the extracellular voltage of a neuronal culture from thousands of
electrodes at once, at tens of kHz per electrode. A single recording is easily tens of
gigabytes, so ordinary tools either cannot open it or load it far too slowly.

bci is meant for the everyday work with such recordings:

- look at the whole array at once and find the active areas;
- look at the raw signal of chosen electrodes;
- detect spikes (action potentials) with several published algorithms and compare them;
- study the activity of the network as a whole: spike rate maps, raster plots,
  network bursts and the order in which electrodes fire within a burst.

The application is written in C# (.NET 8, WinForms). Spike detectors are plugins, so a
new algorithm can be added as a separate DLL without changing the application.

## How it works

1. **Import.** When a BRW file is opened, only its metadata is read: the electrode
   layout, sampling rate, recording length and the conversion from ADC values to
   microvolts. Raw samples stay in the file and are read on demand, block by block,
   for the time window and electrodes being shown or analysed.
2. **Viewing.** The heat map shows all electrodes at the time point chosen with the
   timeline slider. Clicking electrodes adds their signals to the plot. The recording
   can be played back at 1/1000×–1× speed in 1 ms steps.
3. **Spike detection.** A detector from *Analysis → Spikes detection* runs over the
   selected channels. Every detector first filters the signal (see *Signal filters*),
   then applies its own detection rule and a refractory period (1.5 ms by default).
4. **Results.** All detectors share one results window: spike rate heat map, signal
   with spike marks, spike waveforms and raster plot. Spike times can be saved to and
   loaded from CSV, so results of different detectors or sessions can be compared.
5. **Network analysis.** Network bursts are found as moments when a large share of
   electrodes spike within 10 ms bins; the heat map can show the first-spike latency of
   every electrode in a burst.

## Features

### Viewing

- Opens BRW recordings of any size: only metadata is loaded, raw samples are read
  from the file on demand.
- Opens and saves [NWB 2.x](https://www.nwb.org/) (Neurodata Without Borders) files. The
  raw samples go to `/acquisition/ElectricalSeries` unchanged, with the conversion to
  volts, and the electrodes table gives the row and column of each channel on the grid.
  Saving asks for the session, device and electrode metadata: only what is entered is
  written. The spikes of every detector that has some are saved with the recording, in
  `/processing/ecephys/spikes_<detector>` (electrode, peak sample and time, cluster), and
  classified spikes become units in `/units`: a cluster on its electrode, with its spike
  times. Opening the file gives the spikes back to their detectors. Reconstructed neurons
  go to `/analysis/morphology_<detector>` (soma, amplitude, axon electrodes and the
  electrode each was reached from, velocity, in electrode units). A simulated recording
  also saves what it truly contains: `/analysis/simulation_true_spikes` and
  `/analysis/simulation_true_neurons` (somata, axon and dendrite trees). A reconstruction
  from an opened file is then scored against its saved truth. The Pong window saves a
  whole session as NWB (*Save session (NWB)…*): the spikes the electrodes saw (to the
  millisecond), every stimulation pulse with its electrodes and what it was for
  (`/intervals/stimulation`: sensory, hit or miss), the hits and rallies
  (`/intervals/pong_hits`, `/intervals/pong_rallies`), the ball, paddle and motor signal
  tick by tick (`/processing/behavior`), and the game's and culture's settings. The files
  pass the pynwb validator. From other writers, the first
  `ElectricalSeries` of 8- or 16-bit integers is read.
- Heat map of all electrodes at a selected time point, with a timeline slider.
- Heat map modes: spike rate (whole recording or signal window), voltage at the slider
  position, first-spike latency in a network burst.
- Click electrodes on the heat map to plot their signals.
- Playback of the recording at 1/1000×–1× speed, 1 ms steps.

### Spike detectors

Any DLL next to the executable that implements `NeuroInterfaces.IDetectedSpikes` is
loaded and listed under *Analysis → Spikes detection*. Three detectors come with the
application:

- **RMS.** Threshold at k·RMS (RMS estimated per block, both polarities). The simplest
  and fastest detector, a good first look at a recording.
- **Emphasizer** (Oprea, Zhang, Constandinou 2022, doi 10.1101/2022.06.23.497414).
  High-pass filter, then one of the emphasizers NEO, ASO, ED or MTEO (multiresolution
  Teager energy, k = 1, 3, 5 at 30 kHz as in Franke et al. 2010, scaled to the sampling
  rate), then a threshold at p times the moving mean or the median of medians of |ψ|
  over the preceding samples. The emphasizer makes spikes stand out of the noise more
  than the raw signal does. The charts show the filtered signal.
- **FIR** (Franke et al. 2010, doi 10.1007/s10827-009-0163-5), one template per
  channel. Spikes found by the MTEO in the first seconds are aligned into a template,
  from which the optimal linear filter f = R⁻¹ξ / (ξᵀR⁻¹ξ) is computed. The threshold
  on its output minimizes misses plus false detections, the false ones counted from
  the output's negative peaks. Channels whose spikes do not stand out of the noise get
  no filter. The channel list shows each channel's SNR and threshold.

### Signal filters

A library of IIR and FIR filters used by all detectors; the filter is chosen in the
detector's panel: Butterworth or Bessel IIR (order 1–8), or windowed-sinc FIR (Hamming,
Blackman, Kaiser); low-, high- or band-pass; causal or zero-phase (forward and backward, so spike times and shapes are
not shifted). RMS and Emphasizer use a zero-phase high-pass by default.

### Morphology reconstruction

*Analysis → Morphology Reconstruction* finds the soma and the axon of each neuron from the
footprint of its spikes on the array, in electrode units (neighbouring electrodes are 1
apart), so it needs no electrode pitch; with a pitch entered, lengths and velocities are also
given in µm and m/s.

- **Units.** The spikes a detector found on one electrode, split by their classification if
  there is one. Each trigger is moved to its spike's trough, since a detector may mark either
  phase.
- **Footprint.** The zero-phase high-passed signal of every electrode averaged around the
  unit's spikes (−2..5 ms). An electrode belongs to it where the average exceeds 5 times its
  noise, the spread of the spikes there over √spikes, so other neurons' spikes falling in the
  window by chance do not count.
- **Soma.** The electrode with the largest average; its position between electrodes is the
  centre of that electrode and its neighbours, weighted by the soma's share of each one's
  signal.
- **Axon.** On every electrode the soma's waveform and its slope, scaled to fit, are taken
  away; the slope absorbs a soma spike that arrives up to 0.1 ms earlier or later, as one
  mixed with the initial segment's or the dendrites' does. A spike left later than the
  soma's, and at least a quarter of the soma's spike on that electrode, is the axon's. The
  more electrodes and samples are searched, the more noise would pass a fixed threshold by
  chance, so the axon's threshold rises with them (Bonferroni, Student's t): about 0.05
  chance electrodes per neuron on any array. An electrode whose neighbour sees the same
  spike at the same time three times larger lies beside the axon, not on it, and is left
  out. An electrode more than 3 electrodes from the soma and from every other axon
  electrode is taken for noise (on a coarse array, set the gap to 0). In order of their
  delay, axon electrodes join the nearest one reached before, which makes a tree. The
  conduction velocity is the median, over pairs of electrodes on one branch at least 2
  electrodes apart, of their straight distance over their delay (Theil–Sen); the straight
  distance does not zigzag through the electrodes around the axon as the path does. It
  uses the electrodes where the axon's spike is larger than what remains of the soma's, on
  axons that span at least 3 electrodes. With no pitch given, the window shows what pitch
  the median velocity would give at 0.3–0.5 m/s.
- **Large arrays.** Units are averaged in batches that fit in 512 MB, and a neuron keeps the
  averages of its electrodes above the threshold only.
- **Merging.** A neuron is detected near its soma and along its axon; units whose somata lie
  on the same or neighbouring electrodes and whose spikes mostly come together at one delay
  (the peak of their cross-correlogram) are one neuron.
- **Separate wells.** When the array is divided into wells, each with its own culture, a block size (rows × columns) keeps every footprint
  within its own block.

The window shows the axon's threshold each neuron was searched with; *Chance axon
electrodes* = 0 keeps it at the threshold entered, however large the array.

A second method, **search on each spike**, is a breadth-first search: from the unit's
electrode at the spike's trough, every neighbour whose signal exceeds the threshold (in noise
levels of that electrode) within ±0.5 ms of the electrode it is reached from joins, at the
time of its extremum, and the search goes on from there. Electrodes reached on at least half
of the unit's spikes make the neuron: the largest is the soma, those reached later the axon,
each hanging from the electrode it was most often reached from. The map can show on what
share of the spikes each electrode was reached. It needs an axon spike well above the noise
of one spike; the footprint method finds weaker axons, since averaging lowers the noise.

The neurons can be saved to CSV. *Compare with truth...* loads the true morphology the
simulator saved, reports how far the reconstruction is from it, and draws the true somata,
axons and dendrites in gray.

On the simulator (16×16 electrodes, 42 µm, 10 neurons, spikes found by the RMS detector),
every neuron was found once; the soma was 0.2 electrodes from the true one (the nearest
electrode alone is 0.45 off), 98 % of the axon electrodes lay on the true axon, and the
velocity was within 2 %. With branched axons, dendrites, an initial segment, velocities
differing by ±30 % and network bursts (spikes split by neuron), 97 % of the axon electrodes
were right, 97 % of the true ones were found, and the velocity was within 1 %.
With 20 µV axon spikes against 10 µV of noise the search on each spike found no axon; with
100 µV and a threshold of 3σ it found 73 % of the axon electrodes, 95 % of them right.

**From a culture.** The simulator can record a saved culture (*Firing of a saved culture*):
the culture runs for the recording's time, and its neurons on the lowest layer fire in the
recording where the culture has them, each with an axon, dendrites and a waveform; the
axons conduct at the culture's velocity (electrodes per ms × pitch), so the delays along
them are those of its synapses. The truth (spikes and morphology) is kept, and saved to NWB,
so the whole chain culture → raw recording → detection → morphology can be scored. On a
12×12 culture of 60 neurons (10 electrodes/ms, 42 µm, 20 s, RMS detector) it found 33
neurons, none extra, out of the 47 electrodes nearest a soma (without spike sorting,
neurons at one electrode are one), and the velocity within 2 %. Simulated neurons of the
same density and rate gave 36 of 50; the axon electrodes were less often right (71 % against
91 %), since neurons of a culture fire with their synaptic partners, whose somata the
average then shows too.

**Units on each electrode.** Spikes of one electrode are one unit, or split by the
detector's classification, or — the default when there is none — sorted right before
reconstruction: principal components of each spike's waveform on the signal as averaged,
k-means on each electrode apart, up to 4 units by silhouette. Parts of one neuron's spikes
(k-means splits a neuron whose spikes vary in size; neighbouring electrodes catch some
spikes each) give the same footprint, so the same soma: units whose somata lie on the same
electrode within 0.1 electrode, and whose spikes never come within 1.5 ms of each other (a
neuron's refractory period; two neurons' do now and then), are one neuron. On the culture
above (two cultures, 20 s) sorting found 48 of 60 neurons, 1 extra, against 30–33 with one
unit per electrode; more axon electrodes were right (86–87 % against 51–71 %) and the
velocity was measured on 12–14 neurons instead of 6–9. From the spikes found live: 44,
2 extra. On sparse neurons (10 on 16×16) it found all 10, none extra.

### Live recording

A device that can stream (`IStreamingDevice`: chunks of samples as they are recorded) gets
a *live* item in the Device menu. Its window shows, while it records, each electrode's
spike rate over the last second and a raster of the last 5 s, from an online detector: a
detector plugin that implements `IOnlineDetection` (RMS, Emphasizer, FIR) gives one with
the parameters of its own window. Stop opens the recording as a recorded one, with the spikes found given to that
detector's window, so the morphology is reconstructed from them as from any detection.

- **Online RMS detector.** As the RMS detector, but the high-pass runs forward only (a
  zero-phase filter needs samples not yet recorded), the threshold is k × the RMS of the last
  whole block (of all samples so far until then, after 20 windows), and a spike is reported
  when its peak search ends: at most the post-peak part of the window (2 ms by default)
  after its peak. How the stream is cut into chunks does not change what it finds. On the
  simulator (16 electrodes, 20 s) it found 99.6 % of the true spikes, 99.9 % of what it
  found true.
- **Online Emphasizer detector.** Sample by sample, with a causal high-pass. The mean and
  median thresholds read only the samples before a crossing, so live it finds exactly what
  the whole recording does with the same filter. The block median and the MTEO's noise
  levels come from the last whole block (of the samples so far until then). A spike is
  reported once its peak search is over. MTEO with the block median: 99.8 % of the true
  spikes, 97 % of what it found true (98 % on the whole recording); 256 electrodes at
  about 2× real time.
- **Online FIR detector**, on at most 8 channels: each channel learns its filter from its
  first seconds (nothing is reported before), then runs it on every sample; a spike is
  reported at most two template lengths after its peak. On the simulator it found all the
  true spikes after training, none false. A stream with more channels gets a message to use
  RMS or Emphasizer.
- **The simulator streams a saved culture** (`CultureStream`): the signal is made chunk
  by chunk as the culture runs, as a recording of the culture makes it, in real time ×
  a speed (0: as fast as it can; 12×12 electrodes ran about 8× real time). The culture
  runs 2 ms ahead of the samples given out, since a spike's waveform starts before its
  trough. Chunk size does not change the signal.

- **Replay of the open recording** (Device > *Replay the open recording live...*): the
  recording is read as a device would give it (`RecordingStream`), chunk by chunk from a
  chosen moment (the time line's by default), in real time × a speed (0: as fast as it can),
  through the online detector chosen; Stop gives the spikes found to that detector's window.
  It shows what a live session on this recording would have seen, and when.

Culture → live stream → online RMS → morphology, on the culture above: 32 neurons, none
extra, out of 47 electrodes nearest a soma, velocity within 2 %; fewer axon electrodes
were right (52 % against 71 % from the whole recording).

### Network activity

- Raster plot of the detected spikes.
- Network burst detection (share of electrodes spiking within 10 ms bins).
- First-spike latency map for a burst.

### Culture training (simulator, work in progress)

A closed loop (`IClosedLoop`: time moves on in 1 ms steps, the program sees the spikes and
may pulse electrodes) and a simulated culture behind it (`CultureNetwork`): Izhikevich
regular-spiking and fast-spiking neurons spread over the array, local synapses with delays
that grow with distance, short-term depression (Tsodyks–Markram) and STDP (Izhikevich
2006), or rewarded STDP as a culture that learns by construction. With the defaults it
fires at about 1.5 Hz in network bursts and stays so under STDP. The neurons may lie in
several layers over the array (`Layers`); electrodes see and stimulate only those near
them, so the layers above the lowest are hidden, as in a thick culture or an organoid.
With 3 layers of 1000 neurons each, a sixth of them is seen, the rate stays the same, and
a planted pathway (+4) still shows in every culture, at about half the tracking (+0.04
against +0.07 with one layer).

Pong on it (`PongGame`, after Kagan et al. 2022): the ball's height picks one of 8 sensory
electrodes in the middle row, its distance the pulse rate (1–4 Hz); the rows above move
the paddle up, those below down, each against its usual rate, counting only spikes within
40 ms of a sensory pulse. Faster pulses, as in the paper, fail here: with short-term
depression the response to a 10 Hz train on one electrode fades within a second, and the
culture's own bursts then steer the paddle. Conditions: feedback (a predictable pulse train
after a hit, random pulses after a miss), no feedback, silent.

`PongExperiment` plays arms × cultures in parallel, each seed the same culture in every
arm, measured minute by minute: hit share, and *tracking*, the correlation of the motor
signal with the ball's height. Arms compare culture by culture with an exact
Wilcoxon signed-rank test (`RankTests`). Calibrated with a positive control, a pathway
planted from the sensory electrodes to the right motor region (12 cultures, 10 min):

| Planted | Tracking Δ | p, 6 cultures | Hit share Δ | p, 12 cultures |
|---|---|---|---|---|
| +2 | +0.04 | 0.016 | +0.025 | 0.002 |
| +4 | +0.06 | 0.016 | +0.027 | 0.006 |
| +8 | +0.06 | 0.016 | +0.037 | 0.026 |
| +8 the wrong way | −0.09 | 1 | −0.057 | 0.998 |

Tracking sees even the weakest pathway in every culture (0.016 is the smallest p six
pairs allow); the hit share needs about twice as many cultures (with 6 it was p 0.03–0.16).
Random halves of the unplanted cultures gave p < 0.05 in 5 % of splits. The cultures do not learn the game by
themselves yet.

**Feedback against stimulus avoidance.** Two ways a culture might learn the game without a
planted pathway, each against a *yoked* control: another culture given exactly the same
pulses at the same times, so that only the contingency differs (`PongCondition.Yoked`
replays a `PongRecording`).

- *Feedback* (Kagan et al. 2022): a predictable pulse train after a hit, random pulses
  after a miss.
- *Stimulus avoidance* (Sinapayen et al. 2017): the ball's pulses come every 100 ms until
  the response to one moves the paddle towards the ball, then pause for 1 s. No hit or miss
  feedback.

Over 6 h with weak STDP, on 16 cultures, avoidance hit more often than its yoked control in
every 30 min block (12–15 of 16 cultures, p ≤ 0.01, about +3 points). Feedback did so only
now and then. The synapses from the sensory to the right motor region did not change in
either. *Open-loop probes* tell learning from the loop: before the game and after every
block, every culture is given the same recorded ball, with its sensory pulses only, and the
paddle is scored as it would have moved. In the probes the advantage was gone (p 0.08–0.99,
figure C). Avoidance wins while the loop is closed the way a bacterium's run-and-tumble
does: pulses stop when the paddle happens to move the right way. So a yoked control alone
cannot show that a culture learnt. With the paddle put back in the middle after every
return (`CentreAfterReturn`), a sensory electrode always asks the same direction of the
culture, but a pilot was still at chance.

**One culture against its own replay** (`PongCrossover`), as a rented culture would be
tested: closed-loop sessions alternate with replays of themselves on the same culture, each
followed by a probe. On an 8×8 array, 10 pairs of 10 min showed the loop effect in 5 of 8
single cultures (p < 0.05) and in 8 of 8 together (p 0.004), with nothing in the probes.

### Responsive stimulation against seizures (simulator)

A model of epilepsy therapy in the spirit of responsive neurostimulation (`Seizures`, the
Program menu's *Epilepsy* window). Slow NMDA-like excitation with a magnesium block
(`NmdaRatio`) makes bursts outlast their first wave. Slow GABA-like inhibition
(`GabaRatio`), weakened as in Dravet syndrome, gives the mix of short bursts and rare
seizure-like events (SLE) of an epileptic culture. A causal trigger (`ResponsiveStimulator`)
fires when a burst has lasted 100 ms. It caught every SLE at about 21 triggers per minute,
but only 18–56 % of triggers became SLE.

- *Acute.* No stimulus aborted an event. Electrical pulses or optogenetic-like light on
  the inhibitory neurons only shifted it in time: the culture rebounded once they stopped,
  and over 4 s the net change was within ±10 %.
- *Chronic.* Under STDP, 2 h of responsive light lowered the SLE rate, but a yoked control
  given the same light at random times lowered it just as much (−14.2 against −14.9 SLE/min;
  untreated cultures went up, +8.3). The effect is the dose of light, not its timing.

![Responsive stimulation on a simulated epileptic culture](docs/images/epilepsy.png)

*Responsive stimulation on a simulated culture. **A** One culture with healthy and with
weakened slow inhibition: the weakened one has seizure-like events (shaded) among its
bursts. **B** The rate of the excitatory neurons around each trigger, light against sham on
the same cultures. The light silences the seizure while it is on, then the culture fires
again harder (a rebound) and the next wave comes later. **C** Two hours of light at every
onset under STDP, against a yoked group given the same light at random times and a group
given none. Seizures fall the same in both lit groups, and rise without light. Drawn by
[docs/figures/epilepsy.py](docs/figures/epilepsy.py) from `Experiments figure-epilepsy`
and `seizure-chronic-light`.*

### Cortical Labs CL1 (`cl1/`)

Python for a culture rented on Cortical Labs' cloud through their CL API (64 electrodes,
25 kHz). Three parts:

- `sanity.py`: a day-one go/no-go before any game. It checks the stimulus current,
  spontaneous activity and bursts, evoked responses in the motor regions, how they fade
  with the pulse rate, whether the sensory electrodes send their responses up and down in
  different proportions (in the whole 2–40 ms window and in its direct part, 2–15 ms), and
  drift.
- `culture_source.py`: makes this repository's culture model a data source for the SDK's
  simulator (`cl-sdk`), through `CultureServer`. The same scripts then run against a culture
  that answers stimulation. `CultureSettings.AtPitch` keeps the model's lengths in µm and
  its density on a sparser array.
- Results on the model so far, on an 8×8 array taken as 200 µm apart:
  - the direct part of the response is selective;
  - the network burst that follows is the same whichever electrode set it off, and hides
    that selectivity;
  - with the model's strong short-term depression, the response fades at 4 Hz.

**Closed loop through the signal.** A program may play on the culture as on a real device
(`StreamLoop`, the Pong window's *through the signal*): each millisecond it reads the
stream's raw samples and finds spikes in them online (RMS), and its pulses go through the
stream (`IStimulatingStream`), which a simulated culture delivers at its next millisecond
with an artifact on the electrode pulsed (biphasic, 800 µV, then a 1 ms tail). Detections
within 3 ms after a pulse on their electrode are dropped as its artifact (a spike evoked
that soon goes with them). The reward still reaches a simulated culture under the stream.
On a 12×12 culture: 96 % of its spikes seen, each 2.4 ms after its peak on average (at most
3 ms: the 1 ms chunk and the detector's 2 ms), a pulse delivered 2 ms after it was asked for,
every artifact detected without blanking and none with it. A stream that keeps no samples
runs as long as the game; on 16×16 electrodes with 1000 neurons it plays at about 3× real
time.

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
| `BrainComputer` | WinForms application; BRW, NWB and EDF import, BRW and NWB export |
| `NwbFormat` | NWB 2.x files (HDF5): recordings, detections, units, morphology, simulation truth, closed-loop sessions |
| `NeuroInterfaces` | Plugin contracts (`IBrainRawData`, `IDetectedSpikes`, `IStreamingDevice`, `IStimulatingStream`, `IOnlineDetection`, ...) |
| `ControlsUI` | Shared UI controls, incl. the spike detector window (`SpikeDetectionView`) that every detector plugin fills with its own parameters |
| `SpikeDetectorRMS`, `SpikeDetectorEmphasizer`, `SpikeDetectorFIR` | Spike detector plugins |
| `SignalFilters` | IIR / FIR filter design and filtering (`FilterSpec` → `SignalFilter`) |
| `SpikeClustering` | Spike classification plugin (PCA / wavelet features, k-means) |
| `MorphologyReconstruction` | Morphology reconstruction plugin (soma and axon from spike-triggered footprints, or by a search on each spike), and its score against a true morphology |
| `DeviceSimulator` | Device plugin that records synthetic spikes with known times, for testing detectors; either neurons of each electrode, or neurons placed over the array with a soma, an axon of known conduction velocity (optionally branched, with an initial segment), dendrites and network bursts, or the neurons of a saved culture firing as it does, also streamed live; it saves their true morphology as JSON |
| `CultureTraining` | Closed-loop training on a culture: Pong (feedback, avoidance, yoked replay, open-loop probes, crossover), directly or through a device's live signal; responsive stimulation against seizures; experiments of arms × cultures, rank tests |
| `Experiments` | Console app that runs the long experiments behind the results by name: `dotnet run -c Release --project BrainComputer/Experiments -- NAME` (`list` lists them) |
| `CultureServer` | The culture model over standard input and output, for `cl1/culture_source.py` |
| `cl1/` (Python) | Sanity tests and the bridge for Cortical Labs' CL1 |
| `docs/figures/` (Python) | Scripts that draw the figures from the experiments' output |
| `BrainComputer.Tests` | Unit tests |

## Class diagrams

Every project has a `ClassDiagram.cd` for the Visual Studio Class Designer
(the *Class Designer* component of Visual Studio must be installed).

## Writing a detector plugin

1. Create a class library that references `NeuroInterfaces` and `ControlsUI`.
2. Implement `IDetectedSpikes` (and `ISignalFilter` if the charts should show the
   filtered signal).
3. Implement `ISpikeDetectorPanel` in a `UserControl` with the detector's parameters,
   and return `new ControlsUI.SpikeDetectionView(panel)` from `IDetectedSpikes.Control`:
   the plugin gets the common results window.
4. Put the built DLL next to `BrainComputer.exe`; the detector appears under
   *Analysis → Spikes detection* on the next start.

A recording device is added the same way through `IBrainDevice`; see `DeviceSimulator`.

## References

- Oprea L., Zhang Z., Constandinou T. G. (2022). doi 10.1101/2022.06.23.497414
- Franke F. et al. (2010). *J. Comput. Neurosci.* doi 10.1007/s10827-009-0163-5
- Kagan B. J. et al. (2022). *Neuron* 110, 3952. doi 10.1016/j.neuron.2022.09.001
- Sinapayen L., Masumori A., Ikegami T. (2017). *PLoS ONE* 12, e0170388. doi 10.1371/journal.pone.0170388
- Shahaf G., Marom S. (2001). *J. Neurosci.* 21, 8782
- Wagenaar D. A., Pine J., Potter S. M. (2004). *J. Neurosci. Methods* 138, 27
- Izhikevich E. M. (2003, 2006, 2007). *IEEE Trans. Neural Netw.* 14, 1569; *Neural Comput.* 18, 245; *Cereb. Cortex* 17, 2443

## How to cite

If you use bci, please cite it. The citation metadata is in [CITATION.cff](CITATION.cff),
and GitHub's *Cite this repository* button gives it as APA or BibTeX:

```bibtex
@software{bci,
  author  = {Sydorenko, Maksym},
  title   = {bci: HD-MEA recordings and closed-loop experiments on simulated neuronal cultures},
  version = {0.1.0},
  year    = {2026},
  doi     = {10.5281/zenodo.25728336},
  url     = {https://github.com/brain-computer-interface/bci}
}
```

The DOI is that of version 0.1.0 on Zenodo; its record links to the DOI of every later
version.

## License

GPL-3.0, see [LICENSE](LICENSE).
