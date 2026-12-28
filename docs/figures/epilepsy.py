"""
The epilepsy figure of the README: docs/images/epilepsy.png.

    py -3.13 docs/figures/epilepsy.py TRACE_FOLDER [CHRONIC] [OUT]

TRACE_FOLDER is what `Experiments figure-epilepsy` writes (bci-experiments/figure-epilepsy in
the temp folder); CHRONIC the report of `Experiments seizure-chronic-light`, kept in
docs/figures/data.
"""

import csv
import re
import sys
from collections import defaultdict
from pathlib import Path

import matplotlib

matplotlib.use("Agg")
import matplotlib.pyplot as plt
import numpy as np

HERE = Path(__file__).resolve().parent
BLUE, ORANGE, AQUA, RED = "#257de0", "#f47230", "#00b894", "#ec4647"
INK, INK2, GRID, BASE = "#191919", "#666666", "#e7e7e7", "#c2c2c2"
SLE_MS = 500

plt.rcParams.update({
    "font.family": ["Segoe UI", "DejaVu Sans"], "font.size": 10,
    "axes.edgecolor": BASE, "axes.labelcolor": INK2, "xtick.color": INK2, "ytick.color": INK2,
    "axes.spines.top": False, "axes.spines.right": False, "axes.titlesize": 11,
    "axes.titleweight": "bold", "axes.titlelocation": "left", "axes.titlecolor": INK,
})


def rows(path: Path) -> list[dict]:
    with open(path, newline="") as f:
        return list(csv.DictReader(f))


def raster(ax, trace: Path, label: str, title: str, show_x: bool) -> None:
    sp = rows(trace / f"raster_{label}.csv")
    t = np.array([float(r["t_ms"]) for r in sp]) / 1000
    ch = np.array([int(r["channel"]) for r in sp])
    sle = [(float(b["start_ms"]) / 1000, float(b["end_ms"]) / 1000) for b in rows(trace / f"bursts_{label}.csv")
           if float(b["end_ms"]) - float(b["start_ms"]) >= SLE_MS]
    for a, b in sle:
        ax.axvspan(a, b, color=RED, alpha=0.28, lw=0)
    ax.scatter(t, ch, s=0.3, color="#555555", lw=0, rasterized=True)
    ax.set_xlim(0, 30)
    ax.set_ylim(256, -1)
    ax.set_yticks([])
    ax.set_ylabel("electrodes")
    ax.spines["left"].set_visible(False)
    if show_x:
        ax.set_xlabel("time, s")
    else:
        ax.tick_params(labelbottom=False)
    n = len(sle)
    ax.set_title(title + (f": {n} seizure-like events (≥ 0.5 s, shaded)" if n else ": no seizure-like events"),
                 fontsize=10, fontweight="normal", color=INK)


def trigger_panel(ax, trace: Path) -> None:
    data = defaultdict(lambda: defaultdict(dict))
    for r in rows(trace / "trigger_rate.csv"):
        data[r["condition"]][int(r["culture"])][float(r["t_ms"])] = float(r["rate_hz"])
    ax.axvspan(0, 1, color=BLUE, alpha=0.10, lw=0)
    ax.text(0.5, 0.72, "light on\ninhibitory\nneurons", transform=ax.get_xaxis_transform(), ha="center", va="top",
            fontsize=8.5, color=INK2)
    for cond, colour, label in (("sham", INK2, "sham: no stimulus"), ("light", BLUE, "light, 1 s")):
        cultures = data[cond]
        t = np.array(sorted(next(iter(cultures.values())).keys())) / 1000
        m = np.array([[cultures[c][k] for k in sorted(cultures[c])] for c in sorted(cultures)])
        for line in m:
            ax.plot(t, line, color=colour, lw=0.6, alpha=0.25)
        mean = m.mean(axis=0)
        ax.plot(t, mean, color=colour, lw=2)
        late = (t > 1.5) & (t < 3.2)
        peak = np.argmax(np.where(late, mean, -1))
        ty = 12 if cond == "sham" else 15
        ax.annotate(label, xy=(t[peak], mean[peak]), xytext=(3.3, ty), color=INK, fontsize=9, va="center",
                    arrowprops=dict(arrowstyle="-", color=colour, lw=0.8, shrinkB=2))
    ax.axvline(0, color=BASE, lw=1)
    ax.set_xlim(-0.5, 5)
    ax.set_ylim(bottom=0)
    ax.set_xlabel("time from the trigger (the burst has lasted 100 ms), s")
    ax.set_ylabel("excitatory rate, Hz per neuron")
    ax.grid(axis="y", color=GRID, lw=0.6)
    ax.set_axisbelow(True)
    ax.text(1.38, 18.5, "rebound when it goes off", color=INK2, fontsize=8.5, va="bottom")
    ax.text(-0.08, 48, "the burst\nthat set it off", color=INK2, fontsize=8.5, ha="right", va="top")
    ax.set_title("B  Light at each onset quiets the seizure only while it is on (8 cultures, thin: each)")


def chronic(path: Path) -> dict:
    """Per group and block: each culture's SLE/min in the test with stimulation paused."""
    pat = re.compile(r"^\s*light (Responsive|Yoked|None)\s+seed\s+(\d+) block (\d+): SLE\s+([\d.]+)/min")
    out = defaultdict(dict)
    for line in path.read_text(encoding="utf-8").splitlines():
        m = pat.match(line)
        if m:
            g, seed, block, sle = m.groups()
            out[(g, int(block))][int(seed)] = float(sle)
    return out


def chronic_panel(ax, path: Path) -> None:
    data = chronic(path)
    blocks = sorted({b for _, b in data})
    ax.axhline(0, color=BASE, lw=1)
    groups = (("Responsive", BLUE, "responsive: light at every onset", -3),
              ("Yoked", ORANGE, "yoked: the same light at another culture's times", 0),
              ("None", AQUA, "none: no light", 3))
    for g, colour, label, dx in groups:
        med = []
        for b in blocks:
            d = np.array([data[(g, b)][s] - data[(g, 0)][s] for s in data[(g, b)]])
            jitter = np.random.default_rng(10 * b + dx + 3).uniform(-1.2, 1.2, len(d))
            ax.scatter(b * 30 + dx + jitter, d, s=10, color=colour, alpha=0.35, lw=0)
            med.append(np.median(d))
        ax.plot(np.array(blocks) * 30 + dx, med, color=colour, lw=2, marker="o", ms=5, mec="white", mew=1.5)
        offset = {"Responsive": -2.2, "Yoked": 2.2}.get(g, 0)
        ax.text(blocks[-1] * 30 + 8, med[-1] + offset, label, color=INK, fontsize=9, va="center")
    ax.set_xticks([b * 30 for b in blocks])
    ax.set_xlim(-8, blocks[-1] * 30 + 150)
    ax.spines["bottom"].set_bounds(-5, blocks[-1] * 30 + 5)
    ax.set_xlabel("minutes of training (tests of 5 min with the light paused)")
    ax.set_ylabel("change in seizure-like\nevents per minute")
    ax.grid(axis="y", color=GRID, lw=0.6)
    ax.set_axisbelow(True)
    n = len(data[("Responsive", 0)])
    ax.set_title(f"C  Under STDP the light lowers seizures for good, but just as much at random times ({n} cultures a group)")


def main() -> None:
    trace = Path(sys.argv[1])
    chronic_file = Path(sys.argv[2]) if len(sys.argv) > 2 else HERE / "data" / "seizure-chronic-light.txt"
    out = Path(sys.argv[3]) if len(sys.argv) > 3 else HERE.parent / "images" / "epilepsy.png"
    have_chronic = chronic_file.exists()
    fig = plt.figure(figsize=(12, 9.6 if have_chronic else 6.4), dpi=150)
    grid = fig.add_gridspec(3 if have_chronic else 2, 2, width_ratios=[1.25, 1],
                            height_ratios=[1, 1, 1.15] if have_chronic else [1, 1], hspace=0.5, wspace=0.28)
    a1 = fig.add_subplot(grid[0, 0])
    a2 = fig.add_subplot(grid[1, 0], sharex=a1)
    raster(a1, trace, "healthy", "healthy slow inhibition (GABA 1.5)", False)
    raster(a2, trace, "severe", "weakened, as in Dravet syndrome (GABA 0.5)", True)
    a1.text(0, 1.22, "A  The same culture, 30 s, with healthy and weakened inhibition", transform=a1.transAxes,
            fontsize=11, fontweight="bold", color=INK)
    trigger_panel(fig.add_subplot(grid[0:2, 1]), trace)
    if have_chronic:
        chronic_panel(fig.add_subplot(grid[2, :]), chronic_file)
    out.parent.mkdir(parents=True, exist_ok=True)
    fig.savefig(out, bbox_inches="tight", facecolor="white")
    print(out)


if __name__ == "__main__":
    main()
