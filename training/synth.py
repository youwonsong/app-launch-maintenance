"""Synthetic images of battery electrode sheet after the coater and after the roll press.

Every image is a dark coated band between two bright strips of bare foil. Masks
mark the defective pixels exactly. All parameters are invented; nothing here is derived from a real production line.

    python synth.py --out ../data
"""
from __future__ import annotations

import argparse
import csv
from dataclasses import dataclass
from pathlib import Path

import cv2
import numpy as np

HEIGHT, WIDTH = 256, 384
MM_PER_PIXEL = 0.05
NOMINAL_WIDTH_PX = 200.0


@dataclass(frozen=True)
class Conditions:
    """Imaging conditions. `shifted` imitates a line whose light and focus have drifted."""

    gain: tuple[float, float] = (0.92, 1.08)
    shading: float = 0.10
    blur: tuple[float, float] = (0.6, 0.9)
    noise: tuple[float, float] = (2.0, 3.5)
    streaks: float = 1.5


NORMAL = Conditions()
SHIFTED = Conditions(gain=(0.68, 0.82), shading=0.25, blur=(1.1, 1.5), noise=(4.0, 6.0), streaks=3.0)


@dataclass(frozen=True)
class Process:
    """What a sheet looks like at one production step, and what can go wrong there."""

    coating_level: float
    texture: tuple[float, float]  # fine and coarse
    streaks: float  # multiplies Conditions.streaks
    defects: tuple[str, ...]


PROCESSES = {
    "coater": Process(72, (2.0, 1.5), 1.0, ("pinhole", "scratch", "agglomerate", "particle", "edge_chip")),
    # Pressing makes the coating smoother and shinier.
    "roll_press": Process(96, (1.4, 1.2), 0.7, ("crack", "wrinkle", "roll_mark", "delamination", "particle")),
}


@dataclass
class Sample:
    image: np.ndarray
    mask: np.ndarray
    label: str
    width_px: float


def _smooth_noise(rng: np.random.Generator, shape: tuple[int, int], sigma: float) -> np.ndarray:
    field = cv2.GaussianBlur(rng.standard_normal(shape).astype(np.float32), (0, 0), sigma)
    return field / (field.std() + 1e-6)


def _soft_blob(shape, cx, cy, rx, ry, angle) -> np.ndarray:
    blob = np.zeros(shape, np.float32)
    cv2.ellipse(blob, ((cx, cy), (2 * rx, 2 * ry), angle), 1.0, -1, cv2.LINE_AA)
    return blob


def _scratch(rng, cx, cy, length, thickness) -> np.ndarray:
    angle = rng.uniform(0, np.pi)
    t = np.linspace(-0.5, 0.5, 24)
    bend = rng.uniform(-0.15, 0.15) * length * (t**2 - 0.08)
    x = cx + t * length * np.cos(angle) - bend * np.sin(angle)
    y = cy + t * length * np.sin(angle) + bend * np.cos(angle)
    points = np.round(np.stack([x, y], axis=1) * 16).astype(np.int32).reshape(-1, 1, 2)
    line = np.zeros((HEIGHT, WIDTH), np.uint8)
    cv2.polylines(line, [points], False, 255, thickness, cv2.LINE_AA, shift=4)
    return line.astype(np.float32) / 255


def _crack(rng, cx, cy, length) -> np.ndarray:
    """A thin line that changes direction at random."""
    steps = np.cumsum(rng.normal(0, 0.45, 9)) + rng.uniform(0, 2 * np.pi)
    x = np.cumsum(np.cos(steps)) * length / 9
    y = np.cumsum(np.sin(steps)) * length / 9
    points = np.stack([cx + x - x.mean(), cy + y - y.mean()], axis=1)
    line = np.zeros((HEIGHT, WIDTH), np.uint8)
    cv2.polylines(line, [np.round(points * 16).astype(np.int32).reshape(-1, 1, 2)], False, 255, 1, cv2.LINE_AA, shift=4)
    return line.astype(np.float32) / 255


def _wrinkle(rng, cx, cy) -> np.ndarray:
    """A soft fold, bright on one side and dark on the other."""
    angle, length, width = rng.uniform(-0.6, 0.6), rng.uniform(70, 160), rng.uniform(3, 5)
    y, x = np.mgrid[0:HEIGHT, 0:WIDTH].astype(np.float32)
    along = (x - cx) * np.cos(angle) + (y - cy) * np.sin(angle)
    across = (y - cy) * np.cos(angle) - (x - cx) * np.sin(angle)
    profile = across / width * np.exp(0.5 - 0.5 * (across / width) ** 2)
    return profile * np.exp(-((along / (length / 2)) ** 4))


def generate(rng: np.random.Generator, label: str, conditions: Conditions = NORMAL,
             process: Process = PROCESSES["coater"]) -> Sample:
    """Draws one sheet. `label` is "good" or one of the defects of the process."""
    shape = (HEIGHT, WIDTH)
    rows = np.arange(HEIGHT, dtype=np.float32)[:, None]

    width = NOMINAL_WIDTH_PX + rng.uniform(-3.0, 3.0)
    center = HEIGHT / 2 + rng.uniform(-4, 4)
    top = np.full(WIDTH, center - width / 2, np.float32)
    bottom = np.full(WIDTH, center + width / 2, np.float32)
    chip = np.zeros(WIDTH, np.float32)
    on_top = rng.random() < 0.5
    if label == "edge_chip":
        x = np.arange(WIDTH)
        depth, half = rng.uniform(4, 12), rng.uniform(5, 16)
        chip = depth * np.exp(-(((x - rng.uniform(40, WIDTH - 40)) / half) ** 4)).astype(np.float32)
    top_edge = top + chip if on_top else top
    bottom_edge = bottom if on_top else bottom - chip

    # Fractional coverage of each pixel by the coating keeps the edges sub-pixel exact.
    coating = np.clip(rows + 0.5 - top_edge, 0, 1) * np.clip(bottom_edge - rows + 0.5, 0, 1)
    mask = np.zeros(shape, np.uint8)
    if label == "edge_chip":
        full = np.clip(rows + 0.5 - top, 0, 1) * np.clip(bottom - rows + 0.5, 0, 1)
        mask[(full - coating) > 0.5] = 255

    texture = process.texture[0] * _smooth_noise(rng, shape, 1.5) + process.texture[1] * _smooth_noise(rng, shape, 12)
    streaks = conditions.streaks * process.streaks * _smooth_noise(rng, (HEIGHT, 1), 1.0)
    coated = process.coating_level + texture + streaks
    foil = 188 + 3.0 * _smooth_noise(rng, shape, 2.0)

    # Harmless marks that a real sheet also has: faint, and not counted as defects.
    for _ in range(rng.integers(0, 5)):
        spot = _soft_blob(shape, rng.uniform(10, WIDTH - 10), rng.uniform(45, 210),
                          rng.uniform(1.0, 3.5), rng.uniform(1.0, 3.5), rng.uniform(0, 180))
        coated = coated + rng.choice([-1, 1]) * rng.uniform(5, 13) * spot

    cx, cy = rng.uniform(30, WIDTH - 30), rng.uniform(55, 200)
    if label == "pinhole":
        r = rng.uniform(1.3, 3.5)
        blob = _soft_blob(shape, cx, cy, r, r * rng.uniform(0.8, 1.2), 0)
        coated = coated + rng.uniform(22, 90) * blob
        mask[blob > 0.5] = 255
    elif label == "scratch":
        line = _scratch(rng, cx, cy, rng.uniform(25, 110), int(rng.integers(1, 3)))
        coated = coated + rng.uniform(13, 45) * line
        mask[line > 0.3] = 255
    elif label == "agglomerate":
        r = rng.uniform(4, 9)
        blob = _soft_blob(shape, cx, cy, r, r * rng.uniform(0.6, 1.0), rng.uniform(0, 180))
        bump = cv2.GaussianBlur(blob, (0, 0), r / 3)
        slope = cv2.Sobel(bump, cv2.CV_32F, 0, 1, ksize=3)
        coated = coated - rng.uniform(10, 24) * bump + rng.uniform(30, 70) * slope
        mask[blob > 0.5] = 255
    elif label == "particle":
        blob = _soft_blob(shape, cx, cy, rng.uniform(1.5, 5), rng.uniform(1.5, 5), rng.uniform(0, 180))
        core = _soft_blob(shape, cx, cy, 1.2, 1.2, 0)
        coated = coated - rng.uniform(25, 45) * blob + rng.uniform(60, 130) * core
        mask[blob > 0.5] = 255
    elif label == "crack":
        line = _crack(rng, cx, cy, rng.uniform(25, 90))
        coated = coated - rng.uniform(25, 55) * line
        mask[line > 0.3] = 255
    elif label == "wrinkle":
        fold = _wrinkle(rng, cx, cy)
        coated = coated + rng.uniform(12, 28) * fold
        mask[np.abs(fold) > 0.5] = 255
    elif label == "roll_mark":
        # Dirt on the roll leaves the same dent once per turn.
        pitch, r, depth = rng.uniform(85, 110), rng.uniform(2.5, 5), rng.uniform(20, 38)
        for x in np.arange(cx % pitch, WIDTH, pitch):
            dent = _soft_blob(shape, x, cy, r, r * 0.8, 0)
            coated = coated - depth * dent
            mask[dent > 0.5] = 255
    elif label == "delamination":
        patch = np.zeros(shape, np.float32)
        for _ in range(rng.integers(3, 7)):
            patch = np.maximum(patch, _soft_blob(shape, cx + rng.normal(0, 5), cy + rng.normal(0, 4),
                                                 rng.uniform(2, 6), rng.uniform(2, 5), rng.uniform(0, 180)))
        coated = coated + rng.uniform(35, 80) * patch
        mask[patch > 0.5] = 255
    elif label not in ("good", "edge_chip"):
        raise ValueError(f"unknown label {label!r}")

    image = foil * (1 - coating) + coated * coating
    ramp = np.linspace(-1, 1, WIDTH, dtype=np.float32)[None, :] * rng.choice([-1, 1])
    image = image * (1 + conditions.shading * ramp) * rng.uniform(*conditions.gain)
    image = cv2.GaussianBlur(image.astype(np.float32), (0, 0), rng.uniform(*conditions.blur))
    image = image + rng.standard_normal(shape) * rng.uniform(*conditions.noise)
    return Sample(np.clip(np.round(image), 0, 255).astype(np.uint8), mask, label, float(width))


def write_split(folder: Path, process: Process, seed: int, good: int, per_defect: int,
                conditions: Conditions = NORMAL, extra_shifted: int = 0) -> None:
    """Writes images/, masks/ and labels.csv. `extra_shifted` appends good sheets in drifted light."""
    (folder / "images").mkdir(parents=True, exist_ok=True)
    (folder / "masks").mkdir(exist_ok=True)
    rng = np.random.default_rng(seed)
    labels = ["good"] * good + [d for d in process.defects for _ in range(per_defect)]
    rng.shuffle(labels)
    jobs = [(str(label), conditions) for label in labels] + [("good", SHIFTED)] * extra_shifted
    with open(folder / "labels.csv", "w", newline="") as f:
        out = csv.writer(f, lineterminator="\n")
        out.writerow(["file", "label", "coating_width_mm"])
        for i, (label, light) in enumerate(jobs):
            sample = generate(rng, label, light, process)
            file = f"{folder.name}_{i:04d}.png"
            cv2.imwrite(str(folder / "images" / file), sample.image)
            if label != "good":
                cv2.imwrite(str(folder / "masks" / file), sample.mask)
            out.writerow([file, label, f"{sample.width_px * MM_PER_PIXEL:.4f}"])


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--out", type=Path, default=Path("../data"))
    args = parser.parse_args()
    # Training images are drawn on the fly in train.py; these splits use other seeds.
    for name, process in PROCESSES.items():
        root = args.out / name
        write_split(root / "validation", process, seed=1001, good=600, per_defect=60)
        write_split(root / "test", process, seed=2002, good=600, per_defect=60)
        write_split(root / "test_shifted", process, seed=3003, good=300, per_defect=30, conditions=SHIFTED)
        write_split(root / "samples", process, seed=4004, good=20, per_defect=4, extra_shifted=4)


if __name__ == "__main__":
    main()
