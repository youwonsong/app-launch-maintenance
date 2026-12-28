# 웹캠으로 직접 검사하기 / Inspecting with a webcam

검은 종이를 전극이라고 생각하고, 직접 만든 불량을 찾아보는 실습이에요.
An exercise: black paper plays the electrode, and you make the defects yourself.

회사의 카메라, 전극 샘플, 기준값은 쓰지 마세요. 집에 있는 재료로 충분해요.
Do not use your employer's cameras, electrode samples or limits. Things from home are enough.

## 준비물 / What you need

- 아래를 비출 수 있는 USB 웹캠과 고정할 받침. 손으로 들면 화면이 계속 흔들려요.
  A USB webcam that can look straight down, and something to hold it. It shakes when held by hand.
- 무늬가 없는 검은 종이 여러 장과 밑에 깔 흰 종이. 구멍이 밝게 보여요.
  Several sheets of plain black paper, and white paper underneath, so that holes look bright.
- 항상 같은 자리에 두는 스탠드. 창문으로 들어오는 햇빛은 계속 바뀌니 가려주세요.
  A desk lamp that stays in one place. Close the curtains, because daylight keeps changing.

## 순서 / Steps

1. **카메라 켜기.** `Webcam` 탭에서 번호를 고르고 `Start`를 눌러요. 노트북 카메라가 나오면 멈추고 다음 번호를 골라요.
   **Start the camera.** On the `Webcam` page choose a number and press `Start`. If you see the laptop's own camera, stop and try the next number.
2. **맞추기.** 화면에 검은 종이만 보이게 하고, 선명해질 때까지 기다려요. 가로 10cm 정도가 보이면 적당해요.
   **Aim.** Only black paper should be in view. Wait until it is sharp. A view about 10 cm wide works well.
3. **고정하기.** `Lock light and focus`를 눌러요. 자동 밝기와 자동 초점이 켜져 있으면 같은 종이도 찍을 때마다 점수가 달라져요. 카메라를 다시 켰다면 다시 눌러요.
   **Lock.** Press `Lock light and focus`. With automatic light and focus, the same sheet scores differently every time. Press it again whenever you restart the camera.
4. **가르치기.** 정상 종이와 불량 종이를 30장씩 찍어요. 최소 10장씩 필요해요. 바늘구멍은 핀홀, 칼자국은 긁힘이에요. 한 장 찍을 때마다 종이를 움직이거나 바꿔요.
   **Teach.** Save about 30 good and 30 defective photos; 10 of each is the minimum. A needle makes pinholes, a knife makes scratches. Move or change the sheet before every photo.
5. **시험하기.** `Use for testing`을 켜고, 가르칠 때 쓰지 않은 새 종이로 정상과 불량을 다시 찍어요. 믿을 숫자는 이쪽이에요.
   **Test.** Tick `Use for testing` and photograph new sheets that were not used for teaching. These are the numbers to trust.

종이를 놓고 손을 치우면 잠시 뒤에 한 번 검사하고, 다시 움직일 때까지 결과를 보여줘요. 조명이 떨려서 계속 `MOVING`이면 `Inspect now`를 눌러요.
Put a sheet down and take your hand away: it is inspected once, and the result stays until something moves. If a flickering lamp keeps it on `MOVING`, press `Inspect now`.

## 해볼 만한 실험 / Things to try

- 스탠드를 끄거나 종이를 치워보세요. "합격"이 아니라 `CHECK CAMERA`가 나와야 해요.
  Switch the lamp off, or take the sheet away. It should say `CHECK CAMERA`, never pass.
- 연필로 아주 작은 점을 찍고, 몇 mm부터 찾아내는지 재보세요.
  Make smaller and smaller marks, and measure the smallest one it finds.
- 과검이 나오면 그 종이를 자세히 보세요. 먼지나 접힌 자국이 있는 경우가 많아요.
  When a good sheet is rejected, look at it closely. Often there is dust or a crease.

## 알아둘 점 / Good to know

- 기준값은 정상 중 가장 높은 점수와 불량 중 가장 낮은 점수의 한가운데예요. 두 점수가 겹치면 불량을 잡는 쪽을 택해서 과검이 늘어요.
  The threshold lies halfway between the highest good score and the lowest defective score. If the two overlap, catching defects wins and overkill goes up.
- 초점이 흐려진 것은 아직 알아채지 못해요. 화면을 직접 보고 확인하세요.
  It does not notice poor focus yet. Check the picture yourself.
- 사진은 내 PC의 `%LocalAppData%\CellSight\webcam`에만 저장되고, 인터넷으로 보내지 않아요.
  Photos stay on your PC, in `%LocalAppData%\CellSight\webcam`. Nothing is sent anywhere.
