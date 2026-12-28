"""
The bci culture model as a data source for the SDK's simulator: the same scripts that run
on CL1 then play against a simulated culture that answers stimulation, instead of the
SDK's random data.

It starts CultureServer (BrainComputer/CultureServer, C#) and talks to it over a pipe:
pulses go to the culture as the simulator commits them, and each read steps the culture
through the frames asked for and brings back its electrode spikes. The SDK hands a source
every stim up to the end of a read before the read itself, so the culture steps strictly
in order and no pulse comes too late.

    import cl, culture_source
    culture_source.use(seed=1)          # before cl.open()

Frames are only noise: spikes come from the model, as on CL1 they come from its detector.
"""

import os
import subprocess
from pathlib import Path

import numpy as np

import cl
from cl.sim import DataSourceBatch, DataSourceSpike, DataSourceStim, SimulatorDataSource, SimulatorDataSourceMetadata

FPS = 25_000
METADATA = SimulatorDataSourceMetadata(channel_count=64, duration_frames=None, seekable=False, supports_accelerated=True)

DEFAULT_SERVER = Path(__file__).resolve().parent.parent / "BrainComputer" / "bin" / "Release" / "net8.0-windows" / "CultureServer.exe"


class CultureSource(SimulatorDataSource):
    def __init__(self, server: str | None = None, seed: int = 1, stdp: float = 0.01, plasticity: str = "Stdp",
                 load: str | None = None, noise_uV: float = 6.0, settle_ms: int = 5000, **options):
        """
        options go to the server as --name value (underscores to dashes): pitch_um (200, CL1's
        array as taken; 42 is the model's own), neurons (by default the model's density over
        the array), spread_um, inhibitory_spread_um, stimulus_radius_um, detect_radius_um,
        stimulus_current, synapses, layers.
        """
        self._server = server or os.environ.get("BCI_CULTURE_SERVER") or str(DEFAULT_SERVER)
        self._args = ["--seed", str(seed), "--stdp", str(stdp), "--plasticity", plasticity, "--settle-ms", str(settle_ms)]
        if load:
            self._args += ["--load", load]
        for name, value in options.items():
            self._args += ["--" + name.replace("_", "-"), str(value)]
        self._noise = noise_uV / 0.195
        self._rng = np.random.default_rng(seed)
        self._proc: subprocess.Popen | None = None
        self._empty = np.zeros(75, dtype=np.float32)

    @property
    def metadata(self) -> SimulatorDataSourceMetadata:
        return METADATA

    def open(self) -> None:
        if not Path(self._server).exists():
            raise FileNotFoundError(f"No culture server at {self._server}: build BrainComputer/CultureServer in Release.")
        self._proc = subprocess.Popen([self._server, *self._args], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                      text=True, bufsize=1)
        ready = self._proc.stdout.readline()
        if not ready.startswith("READY"):
            raise RuntimeError(f"The culture server did not start: {ready!r}")

    def close(self) -> None:
        if self._proc is not None:
            try:
                self._proc.stdin.write("Q\n")
                self._proc.stdin.flush()
                self._proc.wait(timeout=5)
            except Exception:
                self._proc.kill()
            self._proc = None

    def on_stims(self, stims) -> None:
        for s in stims:
            self.on_stim(s)

    def on_stim(self, stim: DataSourceStim) -> None:
        current = max((abs(c) for c in stim.phase_currents_uA), default=0.0)
        self._proc.stdin.write(f"S {stim.timestamp} {stim.channel} {current}\n")

    def read(self, from_timestamp: int, frame_count: int) -> DataSourceBatch:
        self._proc.stdin.write(f"R {from_timestamp} {frame_count}\n")
        self._proc.stdin.flush()
        values = self._proc.stdout.readline().split()
        n = int(values[0])
        spikes = [DataSourceSpike(timestamp=int(values[1 + 2 * k]), channel=int(values[2 + 2 * k]), samples=self._empty)
                  for k in range(n)]
        frames = self._rng.normal(0, self._noise, (frame_count, 64)).astype(np.int16)
        return DataSourceBatch(frames=frames, spikes=spikes)


def make(**config) -> SimulatorDataSource:
    return CultureSource(**config)


def use(**config) -> None:
    """Make the SDK's simulator read from a culture of these settings (call before cl.open())."""
    cl.sim.set_simulator_data_source("culture_source:make", config=config, metadata=METADATA)
