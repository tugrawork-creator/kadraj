**This is not a version of Kadraj, and you don't need to download anything here.** To get Kadraj, go to [kadraj.space](https://kadraj.space) or to the [latest release](https://github.com/tugrawork-creator/kadraj/releases/latest).

Kadraj for Windows will be able to transcribe your recordings on your own computer, starting with version 3.0. The first time you want text in a language, it downloads the file for that language from here. Your recordings are not uploaded.

| File | Language | Size | Model | License |
| --- | --- | --- | --- | --- |
| `tr-1.zip` | Turkish | 35 MB | [ufakzeka-kulak](https://huggingface.co/ufakai/ufakzeka-kulak) by ufakai | [Apache License 2.0](https://www.apache.org/licenses/LICENSE-2.0) |
| `en-1.zip` | English | 105 MB | [Parakeet TDT-CTC 110M](https://huggingface.co/nvidia/parakeet-tdt_ctc-110m) by NVIDIA, packed for ONNX by [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) |

Changes made for Kadraj: both models were converted to ONNX opset 11, so that the machine learning built into Windows 10 and 11 can run them. The weights are unchanged. Neither ufakai nor NVIDIA is affiliated with Kadraj or endorses it.

SHA-256:

```
9b90f6ce1419bb083a87824f41c7d4b30e309107a693706330fa5b13d19f9fa7  tr-1.zip
daf9ff56875eb12d9fec204b340653baa9c0875149d4504320584b96dae382dc  en-1.zip
```
