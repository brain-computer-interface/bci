"""
Running a timed stimulation plan on CL1 (or the SDK's simulator) and keeping every
spike and stim, for analysis afterwards.
"""

from dataclasses import dataclass, field

import numpy as np

import cl

FPS = 25_000
"""Frames per second of CL1."""


@dataclass(frozen=True)
class Pulse:
    """A pulse at a time from the start of the plan, on some channels, of some current."""
    at_s: float
    channels: tuple[int, ...]
    current_uA: float
    label: str = ""


@dataclass
class Session:
    """What a plan gave and got: times in frames from the session's start."""
    start_timestamp: int
    duration_s: float
    spikes: np.ndarray = field(default_factory=lambda: np.zeros((0, 2), dtype=np.int64))
    """(n, 2): frame from the start, channel."""
    stims: np.ndarray = field(default_factory=lambda: np.zeros((0, 2), dtype=np.int64))
    """(n, 2): frame from the start, channel, as the system reports them."""
    planned: list[tuple[int, Pulse]] = field(default_factory=list)
    """Each pulse issued, with the frame it was issued at."""

    def spikes_of(self, channels) -> np.ndarray:
        """Frames of the spikes on any of these channels, sorted."""
        mask = np.isin(self.spikes[:, 1], list(channels))
        return np.sort(self.spikes[mask, 0])


def run(neurons, plan: list[Pulse], duration_s: float, tick_hz: int = 200) -> Session:
    """
    Run a plan: each pulse is issued at the first tick at or after its time, so up to one
    tick late (5 ms at 200 Hz); the stims the system reports are what analysis aligns to.
    """
    plan = sorted(plan, key=lambda p: p.at_s)
    spikes: list[tuple[int, int]] = []
    stims: list[tuple[int, int]] = []
    issued: list[tuple[int, Pulse]] = []
    start: int | None = None
    i = 0
    for tick in neurons.loop(tick_hz, stop_after_seconds=duration_s):
        if start is None:
            start = tick.analysis.start_timestamp
        for s in tick.analysis.spikes:
            spikes.append((s.timestamp - start, s.channel))
        for s in tick.analysis.stims:
            stims.append((s.timestamp - start, s.channel))
        now = tick.iteration_timestamp - start
        while i < len(plan) and plan[i].at_s * FPS <= now:
            p = plan[i]
            neurons.stim(cl.ChannelSet(*p.channels), p.current_uA)
            issued.append((now, p))
            i += 1
    return Session(
        start_timestamp=start or 0,
        duration_s=duration_s,
        spikes=np.array(spikes, dtype=np.int64).reshape(-1, 2),
        stims=np.array(stims, dtype=np.int64).reshape(-1, 2),
        planned=issued,
    )
