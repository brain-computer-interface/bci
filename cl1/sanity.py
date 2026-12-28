"""
Sanity tests of a culture before any game: is the Pong protocol worth running on it?

    py -3.13 sanity.py [--quick] [--out FOLDER] [--toy]

In order (about 15 minutes; --quick about 4, but its 10 pulses an electrode are often too
few to show selectivity: on the model a culture selective with 30 failed with 10):
  1. amplitude    - the current that makes the sensory electrodes evoke spikes reliably;
  2. spontaneous  - activity with no stimulation: active electrodes, bursts;
  3. evoked       - each sensory electrode in turn at 1 Hz: response in the motor regions;
  4. fade         - one electrode at 1, 2, 4 and 10 Hz: how the response fades;
  5. selectivity  - from 3: do the sensory electrodes send their responses up and down in
                    different proportions, significantly and by enough to steer by?
  6. stability    - 2 and 3 again at the end: has the culture drifted?

Each test gives numbers and PASS/FAIL against the thresholds below; all of it, with every
spike and stim, is saved. --toy runs on a made-up responsive culture in the SDK's
simulator, to check the scripts themselves.
"""

import argparse
import datetime as dt
import json
import random
import sys
from pathlib import Path

import numpy as np

import cl
import layout
from protocol import FPS, Pulse, Session, run

# What a culture must show for the game to be worth playing on it.
THRESHOLDS = {
    "active_rate_hz": 0.1,           # an electrode counts as active from this rate
    "min_active_share": 0.5,         # share of recording electrodes active
    "max_burst_time_share": 0.2,     # share of time in network bursts
    "min_evoked": 0.5,               # evoked spikes per pulse (after minus before) of a good electrode
    "max_p": 0.01,                   # and the paired test that after > before
    "min_good_sensory": 4,           # good sensory electrodes of 8
    "min_fade_ratio": 0.5,           # last-5 over first-5 response at 1-4 Hz
    "max_selectivity_p": 0.05,
    "min_selectivity_range": 0.2,    # and the up index (U − D)/(U + D) must range this much over the sensory electrodes
    "stability_range": (0.5, 2.0),   # end over start, for rate and response
}

WINDOW_MS = (2.0, 40.0)
"""A response: spikes in the motor regions this long after a pulse (past the artefact, within the read window)."""

EARLY_MS = (2.0, 15.0)
"""
Its early part: the direct spikes, before a network burst. Their place depends on the
electrode; the burst that may follow is much the same whichever electrode set it off
(Shahaf & Marom 2001, Wagenaar et al. 2004), and in the whole window it can wash out
a selectivity the early part has. Selectivity and fade are measured in both.
"""

MOTOR = layout.UP + layout.DOWN


def ms(frames) -> np.ndarray:
    return np.asarray(frames) / FPS * 1000.0


def count_in(times: np.ndarray, starts: np.ndarray, a_ms: float, b_ms: float) -> np.ndarray:
    """For each start (frames), the spikes (sorted frames) in [start + a, start + b)."""
    a = starts + int(round(a_ms * FPS / 1000))
    b = starts + int(round(b_ms * FPS / 1000))
    return np.searchsorted(times, b) - np.searchsorted(times, a)


def evoked_of(after: np.ndarray, before: np.ndarray) -> tuple[float, float]:
    """
    Evoked spikes per pulse (after minus as long before) and the one-sided signed-rank p
    that after is more. A share of pulses with any spike after would not do: a motor region
    of 30 electrodes has some spike in 38 ms most of the time by itself.
    """
    if len(after) == 0:
        return 0.0, 1.0
    d = after.astype(float) - before.astype(float)
    if not np.any(d != 0):
        return 0.0, 1.0
    from scipy.stats import wilcoxon
    return float(np.mean(d)), float(wilcoxon(d, alternative="greater", zero_method="wilcox").pvalue)


def good(evoked: float, p: float) -> bool:
    return evoked >= THRESHOLDS["min_evoked"] and p <= THRESHOLDS["max_p"]


def stims_on(session: Session, ch: int) -> np.ndarray:
    return np.sort(session.stims[session.stims[:, 1] == ch, 0])


def responses(session: Session, ch: int, region) -> tuple[np.ndarray, np.ndarray]:
    """Per pulse on a channel: spikes in a region after it, and in as long before it (the baseline)."""
    starts = stims_on(session, ch)
    times = session.spikes_of(region)
    after = count_in(times, starts, *WINDOW_MS)
    before = count_in(times, starts, -WINDOW_MS[1], -WINDOW_MS[0])
    return after, before


def train(chans: list[int], rate_hz: float, pulses: int, current: float, t0: float, label: str) -> list[Pulse]:
    return [Pulse(t0 + k / rate_hz, (ch,), current, label) for k, ch in zip(range(pulses), chans * pulses)]


# ---------------------------------------------------------------------------------------- tests

def test_amplitude(neurons, quick: bool) -> dict:
    currents = [0.5, 1.0, 2.0, 4.0] if quick else [0.5, 1.0, 2.0, 3.0, 4.0, 6.0]
    per = 8 if quick else 16
    plan: list[Pulse] = []
    t = 1.0
    for c in currents:
        plan += train(layout.SENSORY, 1.0, per, c, t, f"{c}")
        t += per + 2
    s = run(neurons, plan, t + 1)
    rows = []
    for c in currents:
        stim_times = np.array([f for f, p in s.planned if p.label == f"{c}"])
        # Reported stims nearest the issued ones (within a tick).
        reported = np.sort(s.stims[:, 0])
        idx = np.clip(np.searchsorted(reported, stim_times), 0, max(len(reported) - 1, 0))
        starts = reported[idx] if len(reported) else stim_times
        motor = s.spikes_of(MOTOR)
        after = count_in(motor, starts, *WINDOW_MS)
        before = count_in(motor, starts, -WINDOW_MS[1], -WINDOW_MS[0])
        e, p = evoked_of(after, before)
        rows.append({"current_uA": c, "evoked_per_pulse": e, "p": p, "spikes_after": float(np.mean(after)), "spikes_before": float(np.mean(before))})
    ok = [r for r in rows if good(r["evoked_per_pulse"], r["p"])]
    chosen = ok[0]["current_uA"] if ok else currents[-1]
    return {"rows": rows, "chosen_uA": chosen, "pass": bool(ok), "session": s}


def test_spontaneous(neurons, quick: bool) -> dict:
    seconds = 30 if quick else 120
    s = run(neurons, [], seconds)
    rec = layout.RECORDING
    rates = {ch: float(np.sum(s.spikes[:, 1] == ch) / seconds) for ch in rec}
    active = [ch for ch, r in rates.items() if r >= THRESHOLDS["active_rate_hz"]]
    # Network bursts: 25 ms bins in which at least half the recording electrodes fire (a fifth
    # would be crossed by chance at ~10 Hz an electrode).
    bin_frames = int(0.025 * FPS)
    bins = int(seconds * FPS // bin_frames)
    occupied = np.zeros((bins, len(rec)), dtype=bool)
    col = {ch: i for i, ch in enumerate(rec)}
    for f, ch in s.spikes:
        b = int(f // bin_frames)
        if 0 <= b < bins and ch in col:
            occupied[b, col[ch]] = True
    in_burst = occupied.sum(axis=1) >= max(5, len(rec) // 2)
    starts = int(np.sum(in_burst[1:] & ~in_burst[:-1]) + (in_burst[0] if bins else 0))
    result = {
        "seconds": seconds,
        "mean_rate_hz": float(np.mean(list(rates.values()))),
        "active_share": len(active) / len(rec),
        "burst_time_share": float(np.mean(in_burst)) if bins else 0.0,
        "bursts_per_min": starts / (seconds / 60),
        "rates_hz": rates,
        "session": s,
    }
    result["pass"] = (result["active_share"] >= THRESHOLDS["min_active_share"]
                      and result["burst_time_share"] <= THRESHOLDS["max_burst_time_share"])
    return result


def test_evoked(neurons, current: float, quick: bool) -> dict:
    per = 10 if quick else 30
    order = layout.SENSORY * per
    random.Random(1).shuffle(order)
    plan = [Pulse(1.0 + k, (ch,), current, "evoked") for k, ch in enumerate(order)]
    s = run(neurons, plan, len(order) + 2)
    rows = []
    for ch in layout.SENSORY:
        up, up0 = responses(s, ch, layout.UP)
        down, down0 = responses(s, ch, layout.DOWN)
        anyr, any0 = responses(s, ch, MOTOR)
        first = []
        motor = s.spikes_of(MOTOR)
        for st in stims_on(s, ch):
            j = np.searchsorted(motor, st + int(WINDOW_MS[0] * FPS / 1000))
            if j < len(motor) and motor[j] < st + int(WINDOW_MS[1] * FPS / 1000):
                first.append(ms(motor[j] - st))
        e, p = evoked_of(anyr, any0)
        rows.append({
            "channel": ch, "pulses": int(len(anyr)),
            "evoked_per_pulse": e, "p": p,
            "evoked_up": evoked_of(up, up0)[0],
            "evoked_down": evoked_of(down, down0)[0],
            "median_first_spike_ms": float(np.median(first)) if first else None,
        })
    n_good = sum(good(r["evoked_per_pulse"], r["p"]) for r in rows)
    return {"rows": rows, "good": n_good, "pass": n_good >= THRESHOLDS["min_good_sensory"], "session": s}


FADE_RATES = [1.0, 2.0, 4.0, 10.0]


def test_fade(neurons, current: float, channel: int, quick: bool) -> dict:
    per = 10 if quick else 20
    plan: list[Pulse] = []
    t = 1.0
    for r in FADE_RATES:
        plan += [Pulse(t + k / r, (channel,), current, f"{r}") for k in range(per)]
        t += per / r + 5.0
    s = run(neurons, plan, t + 1)
    result = {"channel": channel, "session": s}
    for name, window in (("full", WINDOW_MS), ("early", EARLY_MS)):
        result[name] = fade_in(s, channel, per, window)
    result["pass"] = result["full"]["pass"] or result["early"]["pass"]
    return result


def fade_in(s: Session, channel: int, per: int, window: tuple[float, float]) -> dict:
    """Evoked spikes of the first and last five pulses of each rate, in a window."""
    motor = s.spikes_of(MOTOR)
    starts = stims_on(s, channel)
    counts = count_in(motor, starts, *window) - count_in(motor, starts, -window[1], -window[0])
    rows = []
    k = 0
    for r in FADE_RATES:
        c = counts[k:k + per]
        k += per
        first, last = float(np.mean(c[:5])), float(np.mean(c[-5:]))
        rows.append({"rate_hz": r, "first5": first, "last5": last, "ratio": last / first if first > 0 else None})
    slow = [x for x in rows if x["rate_hz"] <= 4]
    ok = all(x["ratio"] is not None and x["ratio"] >= THRESHOLDS["min_fade_ratio"] for x in slow)
    return {"window_ms": window, "rows": rows, "pass": ok}


def up_index(u: np.ndarray, d: np.ndarray) -> float:
    """(U − D) / (U + D) of mean evoked spikes up and down (each after minus before): where a response goes, not how big it is."""
    U, D = max(float(np.mean(u)), 0.0), max(float(np.mean(d)), 0.0)
    return (U - D) / (U + D) if U + D > 0 else 0.0


def test_selectivity(evoked: dict, permutations: int = 2000) -> dict:
    """Selectivity in the whole window and in its early part; either will do, and the game reads that one."""
    s: Session = evoked["session"]
    result = {name: selectivity_in(s, window, permutations) for name, window in (("full", WINDOW_MS), ("early", EARLY_MS))}
    result["pass"] = result["full"]["pass"] or result["early"]["pass"]
    return result


def selectivity_in(s: Session, window: tuple[float, float], permutations: int) -> dict:
    """
    Do the sensory electrodes send their responses up and down in different proportions, more
    than by chance (pulses shuffled between electrodes)? The index is normalised: an
    up-minus-down difference would grow with the size of a response, and electrodes that
    only answer more strongly, with the same share up, would look selective.
    """
    up_t, down_t = s.spikes_of(layout.UP), s.spikes_of(layout.DOWN)
    chans, us, ds = [], [], []
    for ch in layout.SENSORY:
        st = stims_on(s, ch)
        us += list(count_in(up_t, st, *window) - count_in(up_t, st, -window[1], -window[0]))
        ds += list(count_in(down_t, st, *window) - count_in(down_t, st, -window[1], -window[0]))
        chans += [ch] * len(st)
    us, ds, chans = np.array(us, dtype=float), np.array(ds, dtype=float), np.array(chans)
    if len(chans) == 0:
        return {"window_ms": window, "pass": False, "p": None, "spread": None, "range": None}

    def indices(labels):
        return {int(ch): up_index(us[labels == ch], ds[labels == ch]) for ch in layout.SENSORY if np.any(labels == ch)}

    def spread(labels):
        return float(np.var(list(indices(labels).values())))

    observed = spread(chans)
    rng = np.random.default_rng(1)
    null = [spread(rng.permutation(chans)) for _ in range(permutations)]
    p = (1 + sum(n >= observed for n in null)) / (1 + permutations)
    # With many spikes a pulse, a difference far too small to steer by is significant: the
    # electrodes must also differ by enough.
    idx = indices(chans)
    span = max(idx.values()) - min(idx.values())
    return {"window_ms": window, "up_index": idx, "spread": observed, "range": span, "p": p,
            "pass": p < THRESHOLDS["max_selectivity_p"] and span >= THRESHOLDS["min_selectivity_range"]}


def test_stability(first_spont: dict, first_evoked: dict, last_spont: dict, last_evoked: dict) -> dict:
    lo, hi = THRESHOLDS["stability_range"]
    rate = last_spont["mean_rate_hz"] / first_spont["mean_rate_hz"] if first_spont["mean_rate_hz"] > 0 else None
    r0 = np.mean([r["evoked_per_pulse"] for r in first_evoked["rows"]])
    r1 = np.mean([r["evoked_per_pulse"] for r in last_evoked["rows"]])
    resp = r1 / r0 if r0 > 0 else None
    ok = rate is not None and resp is not None and lo <= rate <= hi and lo <= resp <= hi
    return {"rate_ratio": rate, "response_ratio": resp, "pass": bool(ok)}


# ----------------------------------------------------------------------------------------- main

def strip(d: dict) -> dict:
    return {k: v for k, v in d.items() if k != "session"}


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--quick", action="store_true", help="shorter tests (about 4 minutes)")
    ap.add_argument("--out", default="sanity-results", help="folder for the results")
    ap.add_argument("--toy", action="store_true", help="run on a made-up responsive culture in the simulator")
    ap.add_argument("--culture", type=int, default=None, metavar="SEED",
                    help="run on the bci culture model of this seed in the simulator (needs CultureServer built)")
    ap.add_argument("--model", action="append", default=[], metavar="NAME=VALUE",
                    help="a culture model setting for --culture, e.g. pitch_um=42 or spread_um=300 (repeatable)")
    ap.add_argument("--current", type=float, default=None, help="skip the amplitude test and use this current, µA")
    args = ap.parse_args()

    if (args.toy or args.culture is not None) and not cl.is_simulator():
        print("--toy and --culture need the SDK's simulator.", file=sys.stderr)
        return 2
    if args.toy:
        cl.sim.set_simulator_data_source("toy_source:make", config={},
                                         metadata=cl.sim.SimulatorDataSourceMetadata(channel_count=64))
    if args.culture is not None:
        import culture_source
        culture_source.use(seed=args.culture, **dict(m.split("=", 1) for m in args.model))

    out = Path(args.out) / dt.datetime.now().strftime("%Y%m%d-%H%M%S")
    out.mkdir(parents=True, exist_ok=True)
    report: dict = {"simulator": cl.is_simulator(), "quick": args.quick, "thresholds": THRESHOLDS}
    sessions: dict[str, Session] = {}

    def keep(name: str, result: dict) -> dict:
        if "session" in result:
            sessions[name] = result["session"]
        report[name] = strip(result)
        verdict = "PASS" if result.get("pass") else "FAIL"
        print(f"{name:12s} {verdict}  " + json.dumps(strip(result), default=str)[:300], flush=True)
        (out / "report.json").write_text(json.dumps(report, indent=2, default=str))
        return result

    with cl.open() as neurons:
        if args.current is None:
            current = keep("amplitude", test_amplitude(neurons, args.quick))["chosen_uA"]
        else:
            current = args.current
        report["current_uA"] = current
        spont = keep("spontaneous", test_spontaneous(neurons, args.quick))
        evoked = keep("evoked", test_evoked(neurons, current, args.quick))
        best = max(evoked["rows"], key=lambda r: r["evoked_per_pulse"])["channel"]
        keep("fade", test_fade(neurons, current, best, args.quick))
        keep("selectivity", test_selectivity(evoked))
        spont2 = keep("spontaneous_end", test_spontaneous(neurons, args.quick))
        evoked2 = keep("evoked_end", test_evoked(neurons, current, args.quick))
        keep("stability", test_stability(spont, evoked, spont2, evoked2))

    np.savez_compressed(out / "sessions.npz", **{f"{k}_spikes": v.spikes for k, v in sessions.items()},
                        **{f"{k}_stims": v.stims for k, v in sessions.items()})
    names = ["amplitude", "spontaneous", "evoked", "fade", "selectivity", "stability"]
    verdicts = {n: report[n]["pass"] for n in names if n in report}
    report["verdict"] = "GO" if all(verdicts.values()) else "NO-GO"
    (out / "report.json").write_text(json.dumps(report, indent=2, default=str))
    print(f"\n{report['verdict']}: " + ", ".join(f"{n} {'ok' if v else 'FAIL'}" for n, v in verdicts.items()))
    print(f"Results in {out.resolve()}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
