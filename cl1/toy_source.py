"""
A made-up responsive culture for the SDK's simulator, only to check the sanity scripts:
every recording electrode fires at random, and a pulse makes electrodes in its column and
the next ones fire 5-15 ms later, the more likely the closer, less so at high pulse rates
(the culture's resources come back over a second). Sensory electrodes of the left half
reach up more than down, of the right half down more than up, so the selectivity test has
something to find. It is not a model of a culture: for that, see the C# culture model.
"""

import math
import threading

import numpy as np

from cl.sim import DataSourceBatch, DataSourceSpike, DataSourceStim, SimulatorDataSource, SimulatorDataSourceMetadata

import layout

FPS = 25_000


class ToyCulture(SimulatorDataSource):
    def __init__(self, rate_hz: float = 1.0, seed: int = 1):
        self._rate = rate_hz
        self._rng = np.random.default_rng(seed)
        self._pending: list[DataSourceSpike] = []
        self._lock = threading.Lock()
        self._resource = 1.0
        self._last_stim = -10 ** 9

    @property
    def metadata(self) -> SimulatorDataSourceMetadata:
        return SimulatorDataSourceMetadata(channel_count=64, duration_frames=None, seekable=True)

    def open(self) -> None:
        pass

    def close(self) -> None:
        pass

    def on_stim(self, stim: DataSourceStim) -> None:
        # Depression: resources used by each pulse, back with a 1 s time constant.
        self._resource = 1 - (1 - self._resource) * math.exp(-(stim.timestamp - self._last_stim) / FPS)
        self._last_stim = stim.timestamp
        gain, self._resource = self._resource, self._resource * 0.5
        r0, c0 = layout.position(stim.channel)
        bias_up = c0 < 4
        spikes = []
        for ch in layout.RECORDING:
            r, c = layout.position(ch)
            if ch == stim.channel or abs(c - c0) > 1:
                continue
            p = gain * 0.6 * math.exp(-abs(r - r0) / 3)
            if (r < r0) == bias_up:
                p *= 1.5
            else:
                p *= 0.5
            if self._rng.random() < min(p, 1.0):
                lag = int(self._rng.uniform(0.005, 0.015) * FPS)
                spikes.append(DataSourceSpike(timestamp=stim.timestamp + lag, channel=ch))
        with self._lock:
            self._pending += spikes

    def read(self, from_timestamp: int, frame_count: int) -> DataSourceBatch:
        to = from_timestamp + frame_count
        frames = self._rng.normal(0, 5, (frame_count, 64)).astype(np.int16)
        n = self._rng.poisson(self._rate * len(layout.RECORDING) * frame_count / FPS)
        spikes = [DataSourceSpike(timestamp=int(from_timestamp + self._rng.integers(frame_count)),
                                  channel=int(self._rng.choice(layout.RECORDING))) for _ in range(n)]
        with self._lock:
            due = [s for s in self._pending if from_timestamp <= s.timestamp < to]
            self._pending = [s for s in self._pending if s.timestamp >= to]
        return DataSourceBatch(frames=frames, spikes=sorted(spikes + due, key=lambda s: s.timestamp))


def make(**config) -> SimulatorDataSource:
    return ToyCulture(**config)
