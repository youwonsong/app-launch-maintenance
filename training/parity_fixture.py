"""Writes the numbers that the C# tests compare against, computed by the Python code.

    python parity_fixture.py
"""
import csv
import json
from pathlib import Path

import cv2
import numpy as np
import onnxruntime

from model import normalize

ROOT = Path(__file__).resolve().parent.parent


def main() -> None:
    session = onnxruntime.InferenceSession(str(ROOT / "models" / "coater.onnx"))
    folder = ROOT / "data" / "coater" / "samples"
    cases = []
    with open(folder / "labels.csv", newline="") as f:
        for row in list(csv.DictReader(f))[:6]:
            image = cv2.imread(str(folder / "images" / row["file"]), cv2.IMREAD_GRAYSCALE)
            x = normalize(image)
            probability = session.run(None, {"image": x[None, None]})[0][0, 0]
            averaged = cv2.blur(probability, (3, 3))[1:-1, 1:-1]
            cases.append({"File": row["file"], "FirstPixel": float(x[0, 0]), "Score": float(averaged.max())})
    out = ROOT / "tests" / "CellSight.Tests" / "parity.json"
    out.write_text(json.dumps(cases, indent=2) + "\n")
    print(f"wrote {out}")


if __name__ == "__main__":
    main()
