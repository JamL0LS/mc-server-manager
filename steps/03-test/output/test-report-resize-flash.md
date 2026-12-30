# Test report: resize flash, v0.9.13

- `dotnet test`: 153 passed, 0 failed. Build: 0 warnings, 0 errors.
- Headless check (stand-in game textures): after three resizes the background's opacity stayed at 1.00; before the fix it dropped to 0.00, 0.00 and 0.34. A page change still fades from 0 to 1.
- Not tested: on Windows, with real game textures, the creatures during a resize, a changed background setting.

## Try on a PC
1. Open each page and drag the window edge wider and narrower. Nothing should flash or blink.
2. Maximize and restore.
3. Switch pages: the background still fades over.
4. In Settings, change the background: it still fades in.
