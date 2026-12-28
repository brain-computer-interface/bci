# CL1 scripts

Python for Cortical Labs' CL1 through their `cl` API. The same scripts run on a real CL1
(Cortical Cloud) and, for development, on the SDK's simulator
([cl-sdk](https://github.com/Cortical-Labs/cl-sdk)).

- `layout.py`: the 8 × 8 array (numbered by column; corners ground, channel 4 reference) and
  the Pong layout on it: sensory electrodes along row 3, up rows 0–1, down rows 5–6.
- `protocol.py`: runs a timed stimulation plan and keeps every spike and stim.
- `sanity.py`: is a culture worth playing Pong on? Amplitude, spontaneous activity,
  evoked responses, fading with pulse rate, selectivity, stability; GO or NO-GO.
- `toy_source.py`: a made-up responsive culture for the simulator, to check the scripts.

## Setup

The SDK needs Python 3.12 or later.

    py -3.13 -m venv .venv
    .venv\Scripts\python -m pip install cl-sdk

## Sanity tests

On the simulator, quickly (accelerated time, no visualisation):

    set CL_SDK_ACCELERATED_TIME=1
    set CL_SDK_VISUALISATION=0
    .venv\Scripts\python sanity.py --toy --quick     # a responsive toy culture: should pass
    .venv\Scripts\python sanity.py --quick           # the SDK's random data: should fail

On a CL1: `python sanity.py` (about 15 minutes). Results, with every spike and stim, go to
`sanity-results/<time>/`.
