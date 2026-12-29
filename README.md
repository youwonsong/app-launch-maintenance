# CellSight

[![CI](https://github.com/youwonsong/app-launch-maintenance/actions/workflows/ci.yml/badge.svg)](https://github.com/youwonsong/app-launch-maintenance/actions/workflows/ci.yml)

A complete vision inspection line for battery electrode, running on one PC: cameras, inspection,
PLC handshake, reject gate, records and alarms.

![The running line: three stations with their latest sheet, gate, counters and reject-rate chart](docs/line.png)

C# / .NET 10, Avalonia (MVVM), OpenCV, PyTorch → ONNX Runtime, Modbus TCP, SQLite, structured JSON logs.
The line's cameras and PLC are virtual, so it runs without any hardware. A USB webcam can be added.

## What happens to one sheet

```
PLC: "sheet 17 is under the camera"
  → take a picture                    no picture: hold the sheet
  → check light and focus             out of limits: "check camera", no verdict on the sheet
  → score every pixel                 OpenCV rules or a U-Net
  → compare with the threshold        pass or reject
  → tell the PLC, over Modbus TCP
PLC: three sheets later, sheet 17 is at the gate
  → open only for "pass". No answer in time counts as a reject.
PC: store the result, update the control chart, raise alarms
```

Each station runs this loop on its own, in [`InspectionStation.cs`](src/CellSight.Core/Line/InspectionStation.cs).

| Station | Pictures | Defects |
| --- | --- | --- |
| Coater | synthetic | pinhole, scratch, agglomerate, particle, chipped edge |
| Roll press | synthetic | crack, wrinkle, roll mark, delamination, particle |
| Coated surface | **real photos** from [CoatingVision](https://doi.org/10.6084/m9.figshare.29260121) | crack, delamination, pinhole, unclassified |

Three switches per station cause trouble on purpose: *more defects*, *dim the light* and *unplug the
camera*. The point is to see that the line tells a bad product from a bad picture.

## Choosing the threshold

![The threshold page: one sheet, the slider, and escapes and overkill at every threshold](docs/threshold.png)

Escapes are defects that passed; overkill is good product thrown away. Every threshold was chosen on the
validation set to let through at most 1% of defects, then frozen and measured on the test set.

| Test set | Method | Escapes | Overkill |
| --- | --- | --- | --- |
| Coater | OpenCV rules | 2.7% (8 of 300) | 2.0% (12 of 600) |
| Coater | Neural network | 0.3% (1 of 300) | 1.2% (7 of 600) |
| Coater, drifted light | OpenCV rules | 0.0% (0 of 150) | 99.3% (298 of 300) |
| Coater, drifted light | Neural network | 0.7% (1 of 150) | 82.0% (246 of 300) |
| Roll press | OpenCV rules | 0.0% (0 of 300) | 3.3% (20 of 600) |
| Roll press | Neural network | 1.0% (3 of 300) | 2.5% (15 of 600) |
| Roll press, drifted light | OpenCV rules | 0.0% (0 of 150) | 88.3% (265 of 300) |
| Roll press, drifted light | Neural network | 0.0% (0 of 150) | 99.3% (298 of 300) |
| Real photos | OpenCV rules | 0.5% (7 of 1481) | 44.3% (105 of 237) |
| Real photos | Neural network | 0.5% (8 of 1481) | 26.2% (62 of 237) |

- **Real photos are much harder.** At the same escape target the network throws away 26% of the good
  samples, the rules 44%. Some of that "overkill" is really defects that nobody marked: several of the
  worst-scoring "good" samples show small dark cracks.
- **On the synthetic sheets, rules and network are close.** Tuning the rules properly mattered more than
  the choice of method.
- **Drifted light ruins both.** They reject most good sheets, so the camera check comes first: it flagged
  all 900 drifted sheets and none of the 1,800 normal test sheets.
- **High overkill hides real trouble.** The photo station is expected to reject 32% on a good day, so its
  control limit sits at 52%. The coater's is 15%, which catches a much smaller rise in defects.

## Try it with a webcam

The *Webcam* page inspects real sheets, such as black paper with pinholes and scratches. The camera runs all
the time. When a sheet lies still it is judged once, and the result stays until something moves. Photos you
save as good or defective set the limits; separate test photos measure them.

![The parameters page: a photo, its result, and contrast, gray value, size, area and light limits](docs/parameters.png)

On the *Parameters* page every change is tried at once on all saved photos and saved with the product. It
comes with public sample photos, so it works without a webcam.
Step by step, in Korean and English: [`docs/webcam.md`](docs/webcam.md).

## Run it

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). Models and sample pictures are in the
repository. Runs on Windows and on x64 Linux.

```
dotnet run -c Release --project src/CellSight.App
dotnet test -c Release
```

Results go to `CellSight/line.db` and logs to `CellSight/logs` in the user's local application data folder.

<details>
<summary>Repeat the training and evaluation</summary>

```
cd training
pip install -r requirements.txt
python synth.py --out ../data
python coatingvision.py <unpacked CoatingVision.zip>
python train.py coater
python train.py roll_press
python train.py coated_surface
python parity_fixture.py
cd ..
dotnet run -c Release --project src/CellSight.Cli -- evaluate coater data models
dotnet run -c Release --project src/CellSight.Cli -- evaluate roll_press data models
dotnet run -c Release --project src/CellSight.Cli -- evaluate coated_surface data models
```

</details>

## How it is built

```
training/                   Python: synthetic sheets, photo preparation, training, ONNX export
src/CellSight.Core
  Line/                       stations, camera, PLC link, virtual PLC, reject gate
  Inspection/                 camera check, rules, network, coating width
  Evaluation/, Monitoring/    thresholds, control chart
src/CellSight.Presentation  view models; no reference to Avalonia
src/CellSight.App           Avalonia window and charts
src/CellSight.Cli           evaluates both methods
tests/CellSight.Tests       includes the whole line over real Modbus TCP, and the real window
```

Decisions worth knowing:

- **Every failure ends in "not a pass".** An unreadable image, an unplugged camera, a late answer or a
  crashed PC all divert the sheet.
- **The verdict carries the sheet number**, and both go to the PLC in one message. The gate stands three
  sheets after the camera, so a verdict without a number could divert the wrong sheet.
- **Inspectors return scores, not verdicts.** The threshold is applied afterwards, so moving the slider
  needs no new inspection. A HALCON-based inspector would be one more `IInspector`.
- **Hardware sits behind small interfaces.** [`Webcam.cs`](src/CellSight.Core/Line/Webcam.cs) is the real
  `ICamera`; an industrial camera would be one more. A real PLC needs its
  address and the same registers as [`PlcLink.cs`](src/CellSight.Core/Line/PlcLink.cs).
- **Python and C# pre-process images separately**, a common source of silent errors. A test compares
  their scores.

## Limits

- **Coater and roll press pictures are invented** by [`training/synth.py`](training/synth.py) from general
  knowledge. Their numbers compare methods under known conditions and do not predict a real line.
- **The photos come from a benchtop coater**, not from production. Nearly every photo has a defect, so good
  samples are quarters of photos without a marked pixel, and some of those hold unmarked specks.
- **Close-up photos show no foil**, so that station can only notice missing light, not poor focus.
- **The webcam page was tested with a video file and simulated pictures**, not yet with a real webcam. It uses
  the OpenCV rules only, cannot measure focus, and is not connected to the PLC and the reject gate.
- The virtual line replays sample pictures in random order. Its speed says nothing about a real camera.

Photos: Sampath et al., *A Defect Dataset for Electrode Coating Manufacturing*,
[CC BY 4.0](https://creativecommons.org/licenses/by/4.0/); see
[`data/coated_surface/README.md`](data/coated_surface/README.md).
