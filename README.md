# CellSight

[![CI](https://github.com/youwonsong/app-launch-maintenance/actions/workflows/ci.yml/badge.svg)](https://github.com/youwonsong/app-launch-maintenance/actions/workflows/ci.yml)

A desktop app that inspects coated battery electrode sheets for defects, and shows what every
threshold setting costs in missed defects and in good parts thrown away.

![The CellSight window: a rejected sheet, the threshold slider with its error curve, and the reject-rate chart](docs/screenshot.png)

C# / .NET 10, Avalonia (MVVM), OpenCV, PyTorch → ONNX Runtime, SQLite, structured JSON logs.

## What it does

1. **Checks the camera first.** Light level, uneven light, focus and noise are measured from the
   sheet itself. If one is out of limits, the app says *check camera* and gives no pass or reject.
2. **Finds defects in two ways**: hand-written OpenCV rules, or a small U-Net trained in PyTorch.
   Both give a score per pixel, so they share one display and one evaluation.
3. **Measures coating width** to a fraction of a pixel.
4. **Shows the threshold trade-off.** Moving the slider updates escapes (defects passed) and
   overkill (good sheets rejected) at once, without running the inspection again.
5. **Watches the reject rate** on a simulated line with a p-chart, and raises an alarm when a lot is
   worse than chance explains.

## Results

All images are **synthetic** (see [Limits](#limits)). Each threshold was chosen on the validation set
to let through at most 1% of defects, then frozen.

| Test set | Method | Escapes | Overkill |
| --- | --- | --- | --- |
| Normal light | OpenCV rules | 2.7% (8 of 300) | 2.0% (12 of 600) |
| Normal light | Neural network | 0.3% (1 of 300) | 1.2% (7 of 600) |
| Drifted light and focus | OpenCV rules | 0.0% (0 of 150) | 99.3% (298 of 300) |
| Drifted light and focus | Neural network | 0.7% (1 of 150) | 82.0% (246 of 300) |

- In normal light the two methods are close. The rules miss mostly small particles.
- When light and focus drift, both reject most good sheets. The camera check flagged all 450 drifted
  sheets and none of the 900 normal test sheets, so the operator is sent to the light instead of
  to the product.
- Coating width: standard deviation of the error 2.5 µm on the test set, at 50 µm per pixel.
- Median time per image on a 4-core CPU without a GPU: 20 ms for the rules, 17 ms for the network.

## Run it

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). The trained model and 44 sample
sheets are in the repository. Runs on Windows and on x64 Linux.

```
dotnet run -c Release --project src/CellSight.App
dotnet test -c Release
```

Results go to `CellSight/results.db` and logs to `CellSight/logs` in the user's local application data
folder.

To repeat the training and the evaluation (about 10 minutes on a CPU):

```
cd training
pip install -r requirements.txt
python synth.py --out ../data
python train.py --out ../models/defectnet.onnx
python parity_fixture.py
cd ..
dotnet run -c Release --project src/CellSight.Cli -- evaluate data models/defectnet.onnx models/evaluation.json
```

## How it is built

```
training/                 Python: synthetic sheets, PyTorch training, ONNX export
src/CellSight.Core          inspection, evaluation, monitoring, storage; no user interface
src/CellSight.Presentation  view models; no reference to Avalonia
src/CellSight.App           Avalonia window and chart controls
src/CellSight.Cli           evaluates both methods and writes models/evaluation.json
tests/CellSight.Tests       unit tests, plus one that renders the real window
```

Decisions worth knowing:

- **`IInspector` returns scores, not a verdict.** The threshold is applied afterwards, which is what
  makes the slider instant. A HALCON-based inspector would be one more implementation.
- **An image that cannot be inspected is never a pass.** It raises an `InspectionException` and counts
  as a reject.
- **Python and C# pre-process images separately**, a common source of silent errors. A test compares
  their scores on the same images.
- **View models do not know Avalonia**, so they are tested without a window and could sit behind WPF.

## Limits

- The images come from [`training/synth.py`](training/synth.py). Its defects, dimensions and light
  are invented from general knowledge of coated sheets, not taken from a production line. The
  numbers above compare methods under known conditions; they do not predict results on real sheets.
- The training and test images come from the same generator, which flatters the neural network.
- The drifted set changes light, focus and noise all together and by a lot. Small drifts near the
  limits are harder to catch and are not measured here.
- The line is simulated from the sample sheets. There is no camera or PLC connection.

Next steps: evaluate on a public dataset of real defects, retrain with varied light, and
measure how small a drift the camera check can catch.
