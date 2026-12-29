WINKYUPSCALER 2 IN FFMPEG FORGE

This folder is part of FFmpeg Forge. Keep it next to the program.

ForgeWinky            the FFmpeg Forge helper (GNU GPL v3, source: Source/winkyhelper/ForgeWinky.cpp)
WinkyUpscaler2-*.onnx the two models, exactly as published by their author, Luca Castelli
                      (zyromay / Winky, https://getwinky.me), https://github.com/zyromay/WinkyUpscaler-2
                      Apache-2.0: LICENSE-WinkyUpscaler2.txt, NOTICE-WinkyUpscaler2.txt
                      SHA-256 Detailed  e971b4d5b189054df60dd7ee37850a4f6739a61c091d8418158fdd240eaf86cf
                      SHA-256 Fast      cb4e1763405fd6eab7cefb734814badb68733643ee656f69d7791e03a8a79479
onnxruntime           ONNX Runtime 1.24.3 (1.23.2 on macOS), Microsoft, MIT: LICENSE-ONNXRuntime.txt,
                      ThirdPartyNotices-ONNXRuntime.txt. Unmodified, from the npm package onnxruntime-node.

Windows only, unmodified files of Microsoft, under Microsoft's own licence terms for redistributable files:
DirectML.dll          DirectML 1.15, https://www.nuget.org/packages/Microsoft.AI.DirectML
msvcp140.dll, msvcp140_1.dll, vcruntime140.dll, vcruntime140_1.dll
                      Visual C++ 2015-2022 runtime, https://learn.microsoft.com/visualstudio/releases/2022/redistribution

PRIVACY
Everything is computed on your computer. ForgeWinky makes no network connection. It turns off the Windows usage events
of ONNX Runtime, and it uses these versions because newer official builds contain a module that sends usage data.
