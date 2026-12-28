"""Trains DefectNet on synthetic sheets and exports it to ONNX.

    python train.py --out ../models/defectnet.onnx
"""
from __future__ import annotations

import argparse
import time
from pathlib import Path

import numpy as np
import onnx
import torch
from torch.nn import functional as F

from model import DefectNet, WithProbability, normalize
from synth import DEFECTS, HEIGHT, WIDTH, generate

CROP = (128, 192)


def make_images(count: int, seed: int) -> tuple[torch.Tensor, torch.Tensor]:
    """Half good sheets, half with one defect."""
    rng = np.random.default_rng(seed)
    images = np.empty((count, 1, HEIGHT, WIDTH), np.float32)
    masks = np.empty((count, 1, HEIGHT, WIDTH), np.float32)
    for i in range(count):
        label = "good" if i % 2 else DEFECTS[(i // 2) % len(DEFECTS)]
        sample = generate(rng, label)
        images[i, 0], masks[i, 0] = normalize(sample.image), sample.mask > 0
    return torch.from_numpy(images), torch.from_numpy(masks)


def crop(images, masks, index, rng) -> tuple[torch.Tensor, torch.Tensor]:
    """Quarter-size windows make an epoch four times faster. Most windows on defective sheets
    contain the defect; the network has no fixed input size, so it still runs on whole sheets."""
    xs, ys = [], []
    for i in index:
        cy, cx = rng.integers(0, HEIGHT), rng.integers(0, WIDTH)
        marked = torch.nonzero(masks[i, 0])
        if len(marked) and rng.random() < 0.8:
            cy, cx = (marked[rng.integers(len(marked))].numpy() + rng.integers(-40, 41, 2))
        top = int(np.clip(cy - CROP[0] // 2, 0, HEIGHT - CROP[0]))
        left = int(np.clip(cx - CROP[1] // 2, 0, WIDTH - CROP[1]))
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
    parser.add_argument("--out", type=Path, default=Path("../models/defectnet.onnx"))
    parser.add_argument("--images", type=int, default=1600)
    parser.add_argument("--epochs", type=int, default=20)
    parser.add_argument("--batch", type=int, default=16)
    parser.add_argument("--seed", type=int, default=7)
    args = parser.parse_args()

    torch.manual_seed(args.seed)
    rng = np.random.default_rng(args.seed + 1)
    images, masks = make_images(args.images, args.seed)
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

    args.out.parent.mkdir(parents=True, exist_ok=True)
    exported = WithProbability(net).eval()
    torch.onnx.export(
        exported, (images[:1],), str(args.out), input_names=["image"], output_names=["probability"],
        dynamo=False, opset_version=17,
    )
    onnx.checker.check_model(str(args.out))
    print(f"wrote {args.out} ({args.out.stat().st_size / 1024:.0f} KB)")


if __name__ == "__main__":
    main()
