# Vision Batch Inspector

Standalone Windows utility for running the existing Cognex VisionPro inspection jobs on saved image files. It does not reference the PLC, camera-acquisition, lighting, or production-sequence projects.

## Requirements

- Windows with .NET Framework 4.7.2 targeting pack
- Cognex VisionPro installed and licensed
- The CAM1 and CAM2 `.vpp` jobs used by the production application

The project defaults `CognexVisionProDir` to `C:\Program Files\Cognex\VisionPro\ReferencedAssemblies`. Override that MSBuild property if VisionPro is installed elsewhere.

## Run

1. Open `VisionBatchInspector.sln` in Visual Studio.
2. Select the CAM1 and CAM2 image folders and their corresponding `.vpp` files.
3. Select **검사 시작** to inspect supported image files in each folder (top-level only; `.bmp`, `.jpg`, `.jpeg`, `.png`, `.tif`, `.tiff`).
4. Review OK/NG/error results in the table and use **CSV 저장** to export them.

Each folder is processed in filename order. Each image is run through its camera's VisionPro job, and the result uses the same `CogDataAnalysisTool1.Results.AggregatePass` check as the production inspection code.
