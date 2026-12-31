# Vision Batch Inspector

Standalone Windows utility for running the existing Cognex VisionPro inspection jobs on saved image files. It does not reference the PLC, camera-acquisition, lighting, or production-sequence projects.

## Requirements

- Windows with .NET Framework 4.7.2 targeting pack
- Cognex VisionPro installed and licensed
- The `.vpp` job for each camera to inspect

The project defaults `CognexVisionProDir` to `C:\Program Files\Cognex\VisionPro\ReferencedAssemblies`. Override that MSBuild property if VisionPro is installed elsewhere.

## Run

1. Open `VisionBatchInspector.sln` in Visual Studio.
2. Select the image folder and corresponding `.vpp` file for CAM1, CAM2, or both. Leave both fields unselected for any camera not being inspected; use **선택 해제** to clear a camera's selection.
3. Select **검사 시작** to inspect supported image files in each folder (top-level only; `.bmp`, `.jpg`, `.jpeg`, `.png`, `.tif`, `.tiff`).
4. Review OK/NG/error results in the table and use **CSV 저장** to export them.
5. Select **종료** or close the window to exit. If an inspection is running, the current image finishes and no further images are started before the application closes.

Each folder is processed in filename order. Each image is run through its camera's VisionPro job, and the result uses the same `CogDataAnalysisTool1.Results.AggregatePass` check as the production inspection code.

## Batch image conversion

Select **BMP 일괄 변환**, choose the source and destination folders and a JPG, PNG, TIFF, or GIF format, then select **변환 시작**. BMP files directly inside the source folder are converted first, followed by each subfolder and its descendants, preserving the source subfolder structure under the destination folder; original files are not changed. The source and destination may be the same folder. Existing output files are skipped rather than overwritten, and each conversion result is logged in the window as it is processed. Closing the window is available after conversion finishes.

NG images are saved as PNG files under `<image folder>\NG\<camera>\<run ID>`. The original filename, including its extension, is retained before `.png`; the source image is not modified. As in the production application, red outlines mark blobs from `CogBlobTool` tools whose names match failed data analysis entries. If no such boundary is available, the image is saved without an outline and the result detail reports this. If the converted image is unavailable, the original is saved without outlines. Image-save or boundary-extraction failures are also reported in the result detail without changing the NG judgment.
