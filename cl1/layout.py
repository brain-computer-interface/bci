"""
The CL1 array as the Pong protocol uses it.

The array is 8 x 8, numbered by column (channel = col * 8 + row), as in the SDK's
common MEA layout (cl/analysis/_metrics/_mea_layout.py). The corners are ground and
channel 4 (row 4, column 0) is the reference: none of them can be stimulated.

The Pong layout keeps clear of them: the sensory electrodes run along row 3, one per
column (the ball's height picks one); rows 0-1 move the paddle up and rows 5-6 down,
two and three rows from the sensory row on either side.
"""

ROWS = COLS = 8
CHANNELS = ROWS * COLS
GROUND = frozenset({0, 7, 56, 63})
REFERENCE = frozenset({4})
NOT_STIMULABLE = GROUND | REFERENCE


def channel(row: int, col: int) -> int:
    """The channel of the electrode at a row and column."""
    if not (0 <= row < ROWS and 0 <= col < COLS):
        raise ValueError(f"No electrode at row {row}, column {col}.")
    return col * ROWS + row


def position(ch: int) -> tuple[int, int]:
    """Row and column of a channel."""
    if not 0 <= ch < CHANNELS:
        raise ValueError(f"No channel {ch}.")
    return ch % ROWS, ch // ROWS


SENSORY_ROW = 3
SENSORY = [channel(SENSORY_ROW, c) for c in range(COLS)]
UP = [channel(r, c) for r in (0, 1) for c in range(COLS) if channel(r, c) not in GROUND]
DOWN = [channel(r, c) for r in (5, 6) for c in range(COLS) if channel(r, c) not in GROUND]
RECORDING = [ch for ch in range(CHANNELS) if ch not in GROUND | REFERENCE]

assert not set(SENSORY) & NOT_STIMULABLE
assert not set(UP) & set(DOWN)
