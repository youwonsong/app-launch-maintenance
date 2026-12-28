"""Prepares photos of real electrode coating for training and evaluation.

The photos are the CoatingVision dataset (Sampath et al., Argonne National Laboratory, CC BY 4.0).
Download CoatingVision.zip from https://doi.org/10.6084/m9.figshare.29260121, unpack it, then:

    python coatingvision.py <unpacked folder>

Two decisions matter for honest numbers:

* Whole coating runs go to one split. Neighbouring video frames show nearly the same spot, so a random
  split would test the network on pictures it has practically seen.
* Each 640x480 photo is cut into four. Nearly every full photo has a defect somewhere; the quarters
  without any marked pixel are the good samples that overkill is measured on.
"""
from __future__ import annotations

import argparse
import csv
from pathlib import Path

import cv2
import numpy as np

HEIGHT, WIDTH = 240, 320
CHANNELS = ("surface_crack", "delamination", "pinhole", "unclassified")
VALIDATION_RUNS = ("R1-700um",)
TEST_RUNS = ("R1-800um", "R7-700um")
SMALLEST_DEFECT = 20  # pixels; quarters with less than this are cut-off defect edges and are left out


def split_of(original_name: str) -> str:
    if original_name.startswith(VALIDATION_RUNS):
        return "validation"
    return "test" if original_name.startswith(TEST_RUNS) else "train"


def quarters(source: Path):
    """Yields split, label, image and mask of every usable quarter."""
    with open(source / "classification" / "labels.csv", newline="") as f:
        rows = list(csv.DictReader(f))
    for row in rows:
        name = Path(row["file_name"]).stem
        image = cv2.imread(str(source / "segmentation" / "images" / f"{name}.jpg"), cv2.IMREAD_GRAYSCALE)
        masks = cv2.imread(str(source / "segmentation" / "masks" / f"{name}.png"), cv2.IMREAD_UNCHANGED) > 0
        masks = masks[..., [2, 1, 0, 3]]  # OpenCV swaps the first and third channel of a PNG
        for top in (0, HEIGHT):
            for left in (0, WIDTH):
                window = (slice(top, top + HEIGHT), slice(left, left + WIDTH))
                areas = masks[window].sum(axis=(0, 1))
                if areas.sum() == 0:
                    label = "good"
                elif areas.sum() < SMALLEST_DEFECT:
                    continue
                else:
                    label = CHANNELS[int(areas.argmax())]
                yield split_of(row["original_file_name"]), label, image[window], masks[window].any(axis=2)


class Writer:
    """Writes the same folder layout as synth.py."""

    def __init__(self, folder: Path) -> None:
        self.folder, self.count = folder, 0
        (folder / "images").mkdir(parents=True, exist_ok=True)
        (folder / "masks").mkdir(exist_ok=True)
        self.file = open(folder / "labels.csv", "w", newline="")
        self.csv = csv.writer(self.file, lineterminator="\n")
        self.csv.writerow(["file", "label", "coating_width_mm"])

    def add(self, label: str, image: np.ndarray, mask: np.ndarray) -> None:
        file = f"{self.folder.name}_{self.count:04d}.png"
        cv2.imwrite(str(self.folder / "images" / file), image)
        if label != "good":
            cv2.imwrite(str(self.folder / "masks" / file), mask.astype(np.uint8) * 255)
        self.csv.writerow([file, label, ""])
        self.count += 1


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("source", type=Path, help="folder that holds classification/ and segmentation/")
    parser.add_argument("--out", type=Path, default=Path("../data/coated_surface"))
    args = parser.parse_args()

    everything = list(quarters(args.source))
    writers = {name: Writer(args.out / name) for name in ("train", "validation", "test")}
    for split, label, image, mask in everything:
        writers[split].add(label, image, mask)

    # The app's sample sheets come from the test runs.
    rng = np.random.default_rng(1)
    samples = Writer(args.out / "samples")
    test = [q[1:] for q in everything if q[0] == "test"]
    chosen = []
    for label, count in (("good", 20), *((c, 5) for c in CHANNELS)):
        pool = [i for i, q in enumerate(test) if q[0] == label]
        chosen += list(rng.choice(pool, min(count, len(pool)), replace=False))
    for i in rng.permutation(chosen):
        samples.add(*test[i])
    for writer in (*writers.values(), samples):
        writer.file.close()
        print(f"{writer.folder}: {writer.count}")


if __name__ == "__main__":
    main()
