"""Small U-Net that marks defective pixels, plus the pre-processing the C# app repeats."""
from __future__ import annotations

import numpy as np
import torch
from torch import nn


def normalize(image: np.ndarray) -> np.ndarray:
    """Divides by the image median, so an overall change in light level cancels out.

    Must stay identical to OnnxInspector.Normalize in the C# project.
    """
    ordered = np.sort(image, axis=None)
    median = max(float(ordered[ordered.size // 2]), 1.0)
    return image.astype(np.float32) / median - 1.0


def _block(inputs: int, outputs: int) -> nn.Sequential:
    return nn.Sequential(
        nn.Conv2d(inputs, outputs, 3, padding=1, bias=False), nn.BatchNorm2d(outputs), nn.ReLU(inplace=True),
        nn.Conv2d(outputs, outputs, 3, padding=1, bias=False), nn.BatchNorm2d(outputs), nn.ReLU(inplace=True),
    )


class DefectNet(nn.Module):
    """Input: 1 x H x W normalized image. Output: 1 x H x W logits. H and W divisible by 8."""

    def __init__(self, base: int = 8) -> None:
        super().__init__()
        widths = [base, base * 2, base * 4, base * 6]
        self.down = nn.ModuleList(_block(i, o) for i, o in zip([1, *widths[:-1]], widths))
        self.up = nn.ModuleList(_block(widths[i] + widths[i - 1], widths[i - 1]) for i in (3, 2, 1))
        self.pool = nn.MaxPool2d(2)
        self.grow = nn.Upsample(scale_factor=2, mode="nearest")
        self.head = nn.Conv2d(base, 1, 1)

    def forward(self, x: torch.Tensor) -> torch.Tensor:
        skips = []
        for i, block in enumerate(self.down):
            x = block(self.pool(x) if i else x)
            skips.append(x)
        for block, skip in zip(self.up, reversed(skips[:-1])):
            x = block(torch.cat([self.grow(x), skip], dim=1))
        return self.head(x)


class WithProbability(nn.Module):
    """What gets exported: the network followed by a sigmoid."""

    def __init__(self, net: DefectNet) -> None:
        super().__init__()
        self.net = net

    def forward(self, x: torch.Tensor) -> torch.Tensor:
        return torch.sigmoid(self.net(x))
