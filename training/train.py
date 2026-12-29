"""Trains DefectNet for one process and exports it to ONNX.

    python train.py coater
    python train.py roll_press
    python train.py coated_surface    (needs the photos from coatingvision.py)
"""
from __future__ import annotations

import argparse
import csv
import time
from pathlib import Path

import cv2
import numpy as np
import onnx
import torch
from torch.nn import functional as F

from model import DefectNet, WithProbability, normalize
from synth import HEIGHT, PROCESSES, WIDTH, Process, generate

PHOTOS = "coated_surface"

CROP = (128, 192)


def make_images(process: Process, count: int, seed: int) -> tuple[torch.Tensor, torch.Tensor]:
    """Half good sheets, half with one defect."""
    rng = np.random.default_rng(seed)
    images = np.empty((count, 1, HEIGHT, WIDTH), np.float32)
    masks = np.empty((count, 1, HEIGHT, WIDTH), np.float32)
    for i in range(count):
        label = "good" if i % 2 else process.defects[(i // 2) % len(process.defects)]
        sample = generate(rng, label, process=process)
        images[i, 0], masks[i, 0] = normalize(sample.image), sample.mask > 0
    return torch.from_numpy(images), torch.from_numpy(masks)


def load_photos(folder: Path, count: int, seed: int) -> tuple[torch.Tensor, torch.Tensor]:
    """All good and all rare samples, and enough of the most common defect to reach `count`."""
    with open(folder / "labels.csv", newline="") as f:
        rows = list(csv.DictReader(f))
    np.random.default_rng(seed).shuffle(rows)
    labels = [row["label"] for row in rows]
    rows.sort(key=lambda row: labels.count(row["label"]))
    images, masks = [], []
    for row in rows[:count]:
        image = cv2.imread(str(folder / "images" / row["file"]), cv2.IMREAD_GRAYSCALE)
        images.append(normalize(image)[None])
        mask = np.zeros_like(image) if row["label"] == "good" else cv2.imread(
            str(folder / "masks" / row["file"]), cv2.IMREAD_GRAYSCALE)
        masks.append((mask > 0).astype(np.float32)[None])
    return torch.from_numpy(np.stack(images)), torch.from_numpy(np.stack(masks))


def crop(images, masks, index, rng) -> tuple[torch.Tensor, torch.Tensor]:
    """Quarter-size windows make an epoch four times faster. Most windows on defective sheets
    contain the defect; the network has no fixed input size, so it still runs on whole sheets."""
    height, width = images.shape[2:]
    xs, ys = [], []
    for i in index:
        cy, cx = rng.integers(0, height), rng.integers(0, width)
        marked = torch.nonzero(masks[i, 0])
        if len(marked) and rng.random() < 0.8:
            cy, cx = (marked[rng.integers(len(marked))].numpy() + rng.integers(-40, 41, 2))
        top = int(np.clip(cy - CROP[0] // 2, 0, height - CROP[0]))
        left = int(np.clip(cx - CROP[1] // 2, 0, width - CROP[1]))
        window = (..., slice(top, top + CROP[0]), slice(left, left + CROP[1]))
        xs.append(images[i][window])
        ys.append(masks[i][window])
    return torch.stack(xs), torch.stack(ys)


def loss_fn(logits: torch.Tensor, target: torch.Tensor) -> torch.Tensor:
    """Cross-entropy with extra weight on rare defect pixels, plus Dice overlap."""
    weight = 1 + 19 * target
    cross_entropy = F.binary_cross_entropy_with_logits(logits, target, weight=weight)
    p = torch.sigmoid(logits)
    dice = 1 - (2 * (p * target).sum() + 1) / (p.sum() + target.sum() + 1)
    return cross_entropy + dice


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("process", choices=[*PROCESSES, PHOTOS])
    parser.add_argument("--out", type=Path, help="default: ../models/<process>.onnx")
    parser.add_argument("--data", type=Path, default=Path("../data"))
    parser.add_argument("--images", type=int, default=1600)
    parser.add_argument("--epochs", type=int, default=20)
    parser.add_argument("--batch", type=int, default=16)
    parser.add_argument("--seed", type=int, default=7)
    args = parser.parse_args()

    out = args.out or Path(f"../models/{args.process}.onnx")

    torch.manual_seed(args.seed)
    rng = np.random.default_rng(args.seed + 1)
    if args.process == PHOTOS:
        images, masks = load_photos(args.data / PHOTOS / "train", args.images, args.seed)
    else:
        images, masks = make_images(PROCESSES[args.process], args.images, args.seed)
    net = DefectNet().to(memory_format=torch.channels_last)
    optimizer = torch.optim.AdamW(net.parameters(), lr=4e-3, weight_decay=1e-4)
    steps = args.epochs * (args.images // args.batch)
    schedule = torch.optim.lr_scheduler.OneCycleLR(optimizer, max_lr=4e-3, total_steps=steps)

    for epoch in range(args.epochs):
        start, total = time.time(), 0.0
        order = torch.randperm(args.images)
        for i in range(0, steps // args.epochs * args.batch, args.batch):
            index = order[i : i + args.batch]
            x, y = crop(images, masks, index.tolist(), rng)
            flips = [axis for axis in (2, 3) if torch.rand(()) < 0.5]
            if flips:
                x, y = x.flip(flips), y.flip(flips)
            loss = loss_fn(net(x.contiguous(memory_format=torch.channels_last)), y)
            optimizer.zero_grad()
            loss.backward()
            optimizer.step()
            schedule.step()
            total += loss.item()
        print(f"epoch {epoch + 1:2d}  loss {total / (steps // args.epochs):.4f}  {time.time() - start:.0f}s", flush=True)

    out.parent.mkdir(parents=True, exist_ok=True)
    exported = WithProbability(net).eval()
    torch.onnx.export(
        exported, (images[:1],), str(out), input_names=["image"], output_names=["probability"],
        dynamo=False, opset_version=17,
    )
    onnx.checker.check_model(str(out))
    print(f"wrote {out} ({out.stat().st_size / 1024:.0f} KB)")


if __name__ == "__main__":
    main()
