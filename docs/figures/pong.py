"""
The Pong figure of the README: docs/images/pong.png.

    py -3.13 docs/figures/pong.py TRACE_FOLDER [RESULTS] [OUT]

TRACE_FOLDER is what `Experiments figure-pong` writes (bci-experiments/figure-pong in the
temp folder); RESULTS the report of `Experiments pong-ka-probe`, kept in docs/figures/data.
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
from matplotlib.patches import Patch

HERE = Path(__file__).resolve().parent
UP, DOWN, SENSORY = "#257de0", "#f47230", "#00b894"
INK, INK2, GRID, BASE, OTHER = "#191919", "#666666", "#e7e7e7", "#c2c2c2", "#efefef"
PADDLE_HEIGHT = 0.3

plt.rcParams.update({
    "font.family": ["Segoe UI", "DejaVu Sans"], "font.size": 10,
    "axes.edgecolor": BASE, "axes.labelcolor": INK2, "xtick.color": INK2, "ytick.color": INK2,
    "axes.spines.top": False, "axes.spines.right": False, "axes.titlesize": 11,
    "axes.titleweight": "bold", "axes.titlelocation": "left", "axes.titlecolor": INK,
})


def rows(path: Path) -> list[dict]:
    with open(path, newline="") as f:
        return list(csv.DictReader(f))


def layout_panel(ax, trace: Path) -> None:
    colour = {"up": UP, "down": DOWN, "sensory": SENSORY, "other": OTHER}
    for r in rows(trace / "layout.csv"):
        ax.add_patch(plt.Rectangle((int(r["col"]) - 0.42, int(r["row"]) - 0.42), 0.84, 0.84,
                                   color=colour[r["region"]], lw=0))
    ax.set_xlim(-0.8, 15.8)
    ax.set_ylim(18.2, -0.8)
    ax.set_aspect("equal")
    ax.axis("off")
    ax.text(7.5, 3.5, "up", color="white", ha="center", va="center", fontsize=10, weight="bold", bbox=dict(fc=UP, ec="none", pad=2))
    ax.text(7.5, 12.5, "down", color="white", ha="center", va="center", fontsize=10, weight="bold", bbox=dict(fc=DOWN, ec="none", pad=2))
    ax.text(7.5, 16.4, "8 sensory electrodes (aqua) in the middle row:\nthe ball's height picks one, its distance the pulse rate",
            ha="center", va="top", fontsize=8.5, color=INK2)
    ax.set_title("A  The array, 16 × 16 electrodes")


def trace_panels(ax_game, ax_raster, trace: Path) -> None:
    ticks = rows(trace / "ticks.csv")
    t = np.array([float(r["t_ms"]) for r in ticks]) / 1000
    t0 = t[0]
    t = t - t0
    ball = np.array([float(r["ball_y"]) for r in ticks])
    ball_x = np.array([float(r["ball_x"]) for r in ticks])
    paddle = np.array([float(r["paddle"]) for r in ticks])
    # Heights drawn with up at the top, as on the array.
    ax_game.fill_between(t, 1 - (paddle - PADDLE_HEIGHT / 2), 1 - (paddle + PADDLE_HEIGHT / 2),
                         color="#dddddd", lw=0)
    # A new serve after a miss: the ball jumps back to the far wall; no line across.
    y = 1 - ball
    y[1:][np.diff(ball_x) > 0.3] = np.nan
    near = ball_x < 0.15
    ax_game.plot(t, y, color=INK, lw=1.2)
    ax_game.plot(t, np.where(near, y, np.nan), color=INK, lw=2.6)
    for r in rows(trace / "events.csv"):
        x = float(r["t_ms"]) / 1000 - t0
        y = 1 - np.interp(x, t, ball)
        if r["event"] == "hit":
            ax_game.plot(x, y, "o", ms=8, mfc=UP, mec="white", mew=2)
        else:
            ax_game.plot(x, y, "x", ms=7, mew=2, color=INK2)
    sensory = [float(r["t_ms"]) / 1000 - t0 for r in rows(trace / "pulses.csv") if r["kind"] == "sensory"]
    ax_game.vlines(sensory, -0.12, -0.04, color=SENSORY, lw=0.8)
    ax_game.set_ylim(-0.14, 1.2)
    ax_game.set_yticks([0, 1], ["bottom", "top"])
    ax_game.set_xlim(0, t[-1])
    ax_game.tick_params(labelbottom=False)
    ax_game.text(0.2, 1.1, "ball (thick: at the paddle's edge)", color=INK, fontsize=8.5, va="bottom")
    ax_game.text(9.6, 1.1, "paddle", color=INK2, fontsize=8.5, va="bottom")
    ax_game.text(14.0, 1.1, "× miss   ● hit", color=INK2, fontsize=8.5, va="bottom")
    ax_game.text(t[-1], -0.08, "sensory pulses  ", color=INK2, fontsize=8, ha="right", va="center",
                 bbox=dict(fc="white", ec="none", pad=0.5))
    ax_game.set_title("B  30 s of play with stimulus avoidance, one simulated culture")

    spikes = rows(trace / "spikes.csv")
    for region, colour in (("up", UP), ("down", DOWN)):
        st = np.array([float(s["t_ms"]) / 1000 - t0 for s in spikes if s["region"] == region])
        ch = np.array([int(s["row"]) * 16 + int(s["col"]) for s in spikes if s["region"] == region])
        ax_raster.scatter(st, ch, s=0.6, color=colour, lw=0, rasterized=True)
    ax_raster.set_ylim(256, -1)
    ax_raster.set_xlim(0, t[-1])
    ax_raster.set_yticks([40, 216], ["up", "down"])
    for tick, colour in zip(ax_raster.get_yticklabels(), (UP, DOWN)):
        tick.set_color(INK)
    ax_raster.set_xlabel("time, s")


def differences(results: Path) -> dict:
    """Per kind (block, probe) and minute: avoid − avoid-yoked hit share of each culture."""
    value = defaultdict(dict)
    pat = re.compile(r"^(block|probe) probe (avoid|avoid-yoked) (\d+) (\d+) hit ([\d.]+)")
    for line in results.read_text(encoding="utf-8").splitlines():
        m = pat.match(line)
        if m:
            kind, arm, seed, minute, hit = m.groups()
            value[(kind, int(minute), int(seed))][arm] = float(hit)
    out = defaultdict(dict)
    for (kind, minute, seed), arms in value.items():
        if len(arms) == 2:
            out[(kind, minute)][seed] = arms["avoid"] - arms["avoid-yoked"]
    return out


def signed_rank_p(d: np.ndarray) -> float:
    from scipy.stats import wilcoxon
    d = d[d != 0]
    return float(wilcoxon(d, alternative="greater").pvalue) if len(d) else 1.0


def result_panel(ax, results: Path) -> None:
    diff = differences(results)
    minutes = sorted({m for k, m in diff if k == "block"})
    ax.axhline(0, color=BASE, lw=1)
    for kind, colour, label, dx in (("block", UP, "during play (closed loop)", -2.5), ("probe", DOWN, "open-loop probe after it", 2.5)):
        med, sig = [], []
        for m in minutes:
            d = np.array(list(diff[(kind, m)].values())) * 100
            jitter = np.random.default_rng(m).uniform(-1.2, 1.2, len(d))
            ax.scatter(m + dx + jitter, d, s=9, color=colour, alpha=0.35, lw=0)
            med.append(np.median(d))
            sig.append(signed_rank_p(d) < 0.05)
        ax.plot(np.array(minutes) + dx, med, color=colour, lw=2, marker="o", ms=5, mec="white", mew=1.5)
        ax.text(minutes[-1] + 9, med[-1], label, color=INK, fontsize=9, va="center")
        for m, s, y in zip(minutes, sig, med):
            if s and kind == "block":
                ax.text(m + dx, 13.2, "*", color=INK, ha="center", fontsize=11)
    ax.set_xlim(15, 470)
    ax.set_ylim(-14, 15)
    ax.set_xticks(minutes)
    ax.set_xlabel("minutes of play")
    ax.set_ylabel("hit share, avoidance − yoked\n(percentage points)")
    ax.grid(axis="y", color=GRID, lw=0.6)
    ax.set_axisbelow(True)
    ax.spines["bottom"].set_bounds(minutes[0] - 5, minutes[-1] + 5)
    ax.text(374, -9.5, "16 cultures; dots: each culture,\nlines: median; * p < 0.05,\none-sided signed rank",
            color=INK2, fontsize=8, ha="left", va="top")
    ax.set_title("C  Avoidance beats its yoked replay while the loop is closed, and not at all once it is open")


def main() -> None:
    trace = Path(sys.argv[1])
    results = Path(sys.argv[2]) if len(sys.argv) > 2 else HERE / "data" / "pong-ka-probe.txt"
    out = Path(sys.argv[3]) if len(sys.argv) > 3 else HERE.parent / "images" / "pong.png"
    fig = plt.figure(figsize=(12, 8.2), dpi=150)
    grid = fig.add_gridspec(3, 2, width_ratios=[1, 2.6], height_ratios=[1.1, 1, 1.35], hspace=0.45, wspace=0.16)
    layout_panel(fig.add_subplot(grid[0:2, 0]), trace)
    ax_game = fig.add_subplot(grid[0, 1])
    ax_raster = fig.add_subplot(grid[1, 1], sharex=ax_game)
    trace_panels(ax_game, ax_raster, trace)
    result_panel(fig.add_subplot(grid[2, :]), results)
    out.parent.mkdir(parents=True, exist_ok=True)
    fig.savefig(out, bbox_inches="tight", facecolor="white")
    print(out)


if __name__ == "__main__":
    main()

