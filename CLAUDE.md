# CellSight

PC 한 대로 도는 배터리 전극 비전 검사 라인이에요. C# / .NET 10, Avalonia, OpenCV, PyTorch를 써요.
A vision inspection line for battery electrode that runs on one PC, in C# / .NET 10, Avalonia, OpenCV and PyTorch.

이 코드는 공부 자료이기도 하니 읽기 쉽게 유지해요. `README.md`부터 읽어요.
The code is also study material, so keep it easy to read. Start with `README.md`.

## 명령어 / Commands

- 실행 / Run: `dotnet run -c Release --project src/CellSight.App`
- 테스트 / Test: `dotnet test -c Release`, `training/`에서 / in `training/`: `python -m pytest -q`
- 테스트 하나만 / One test: `dotnet test -c Release --filter "FullyQualifiedName~Gate_acts"`

## 규칙 / Rules

- 기밀이거나 회사가 소유한 이미지, 기준값, 불량률, 설비 정보는 절대 넣지 않아요. 가상 이미지나 라이선스가 허용하는 공개 자료만 쓰고, 자료 옆에 출처를 적어요.
  Never add confidential or employer-owned images, limits, defect rates or equipment details. Use only synthetic pictures or public data whose licence allows it, and name the source next to the data.
- 모든 고장은 "합격 아님"으로 끝나야 해요. 이미지가 없거나, 답이 없거나, 읽을 수 없으면 배출해요.
  Every failure must end in "not a pass": no image, no answer and an unreadable image all divert the sheet.
- 기준값과 규칙은 검증용 이미지로만 정해요. 시험용 이미지는 마지막 수치를 잴 때만 써요.
  Choose thresholds and tune rules on the validation set only. The test set is for the final number.
- 작고 단순한 방법을 골라요. 주석에는 코드가 하는 일이 아니라 그렇게 한 이유를 써요.
  Prefer a small, plain solution. Comment why something is done, not what the line does.
- 코드를 고친 뒤에는 테스트를 돌려요.
  Run the tests after changing code.

## 깨지기 쉬운 곳 / Easy to break

- `training/model.py`의 `normalize()`와 C#의 `OnnxInspector.Normalize`는 계산이 똑같아야 해요. 둘 중 하나를 고치거나 코터 모델을 다시 학습하면 `training/parity_fixture.py`를 돌려요.
  `normalize()` in `training/model.py` and `OnnxInspector.Normalize` in C# must stay identical. After changing either, or retraining the coater model, run `training/parity_fixture.py`.
- 모델이나 규칙을 바꾸면 평가를 다시 돌려요(명령은 `README.md`에 있어요). 프로그램이 `models/<process>.json`에서 기준값을 읽어요.
  After changing a model or its rules, run the evaluation again (commands in `README.md`). The app reads its thresholds from `models/<process>.json`.
- `CellSight.Core`와 `CellSight.Presentation`은 Avalonia를 참조하면 안 돼요.
  `CellSight.Core` and `CellSight.Presentation` must not reference Avalonia.
