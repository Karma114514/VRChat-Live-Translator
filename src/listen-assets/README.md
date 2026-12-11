Resources embedded in the Windows x64 build. They are used only by the listening feature.

- `silero-v6.2.onnx`: `src/silero_vad/data/silero_vad.onnx` from
  [Silero VAD v6.2](https://github.com/snakers4/silero-vad/tree/be95df9152c0d7618fa1edfeb296fc3dae32376f).
  SHA-256: `1a153a22f4509e292a94e67d6f9b85e8deb25b4988682b7e174c65279d8788e3`.
- `onnxruntime-x64.dll.gz`: gzip of the unmodified `runtimes/win-x64/native/onnxruntime.dll`
  from [Microsoft.ML.OnnxRuntime 1.20.1](https://www.nuget.org/packages/Microsoft.ML.OnnxRuntime/1.20.1).
  Uncompressed SHA-256: `4cb41e89b8bf30578e1dd95e9c40292d61974a4bfcd666409302c4f0c5aa8ce0`.
  This is the CPU runtime and requires the Microsoft Visual C++ x64 runtime.
- `pyannote-segmentation-3.0.int8.onnx`: `model.int8.onnx` from the
  [sherpa-onnx export of pyannote/segmentation-3.0](https://huggingface.co/csukuangfj/sherpa-onnx-pyannote-segmentation-3-0/blob/main/model.int8.onnx).
  SHA-256: `d582f4b4c6b48205de7e0643c57df0df5615a3c176189be3fc461e9d18827b5d`.
  The app uses this model locally to review uncertain speaker changes.

The original MIT license files and the ONNX Runtime third-party notices accompany the assets and
are also embedded in the executable.
