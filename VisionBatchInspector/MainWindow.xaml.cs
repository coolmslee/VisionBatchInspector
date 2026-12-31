using Cognex.VisionPro;
using Cognex.VisionPro.Blob;
using Cognex.VisionPro.Display;
using Cognex.VisionPro.ImageFile;
using Cognex.VisionPro.ImageProcessing;
using Cognex.VisionPro.ResultsAnalysis;
using Cognex.VisionPro.ToolGroup;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Forms = System.Windows.Forms;

namespace VisionBatchInspector
{
    public partial class MainWindow : Window
    {
        private static readonly string[] ImageExtensions =
        {
            ".bmp", ".jpg", ".jpeg", ".png", ".tif", ".tiff"
        };

        public ObservableCollection<InspectionResult> Results { get; } =
            new ObservableCollection<InspectionResult>();

        private Thread _inspectionThread;
        private volatile bool _shutdownRequested;
        private bool _shutdownComplete;
        private string _cam1Vpp = "";
        private string _cam2Vpp = "";

        public MainWindow()
        {
            InitializeComponent();
            DataContext = this;
        }

        private void Exit_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void OpenImageConverter_Click(object sender, RoutedEventArgs e)
        {
            var window = new ImageConverterWindow { Owner = this };
            window.ShowDialog();
        }

        protected override async void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            if (e.Cancel || _shutdownComplete)
                return;

            if (_shutdownRequested)
            {
                e.Cancel = true;
                return;
            }

            var inspectionThread = _inspectionThread;
            if (inspectionThread == null || !inspectionThread.IsAlive)
                return;

            e.Cancel = true;
            _shutdownRequested = true;
            MainContent.IsEnabled = false;
            StatusText.Text = "현재 검사를 마치고 종료하는 중...";

            await Task.Run(() => inspectionThread.Join());
            _shutdownComplete = true;
            Dispatcher.BeginInvoke(new Action(Close));
        }

        private void BrowseFolder_Click(object sender, RoutedEventArgs e)
        {
            var button = (Button)sender;
            var dialog = new Forms.FolderBrowserDialog
            {
                Description = button.Tag.ToString() == "1" ? "CAM1 이미지 폴더 선택" : "CAM2 이미지 폴더 선택",
                ShowNewFolderButton = false
            };

            if (dialog.ShowDialog() != Forms.DialogResult.OK) return;

            if (button.Tag.ToString() == "1")
                Cam1FolderText.Text = dialog.SelectedPath;
            else
                Cam2FolderText.Text = dialog.SelectedPath;
        }

        private void BrowseVpp_Click(object sender, RoutedEventArgs e)
        {
            var button = (Button)sender;
            var dialog = new OpenFileDialog
            {
                Title = button.Tag.ToString() == "1" ? "CAM1 VPP 선택" : "CAM2 VPP 선택",
                Filter = "VisionPro Job (*.vpp)|*.vpp|All files (*.*)|*.*",
                CheckFileExists = true
            };

            if (dialog.ShowDialog() != true) return;

            if (button.Tag.ToString() == "1")
            {
                _cam1Vpp = dialog.FileName;
                Cam1VppText.Text = dialog.FileName;
            }
            else
            {
                _cam2Vpp = dialog.FileName;
                Cam2VppText.Text = dialog.FileName;
            }
        }

        private void ClearCamera_Click(object sender, RoutedEventArgs e)
        {
            if (((Button)sender).Tag.ToString() == "1")
            {
                Cam1FolderText.Text = "";
                Cam1VppText.Text = "VPP: 미선택";
                _cam1Vpp = "";
            }
            else
            {
                Cam2FolderText.Text = "";
                Cam2VppText.Text = "VPP: 미선택";
                _cam2Vpp = "";
            }
        }

        private void RunInspection_Click(object sender, RoutedEventArgs e)
        {
            var inputs = new[]
            {
                new CameraInput("CAM1", Cam1FolderText.Text.Trim(), _cam1Vpp),
                new CameraInput("CAM2", Cam2FolderText.Text.Trim(), _cam2Vpp)
            }
            .Where(input => !string.IsNullOrWhiteSpace(input.Folder) || !string.IsNullOrWhiteSpace(input.Vpp))
            .ToArray();

            if (inputs.Length == 0)
            {
                MessageBox.Show("검사할 CAM의 이미지 폴더와 VPP 파일을 선택하세요.", "검사 설정", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            foreach (var input in inputs)
            {
                if (!Directory.Exists(input.Folder))
                {
                    MessageBox.Show(input.Camera + " 이미지 폴더를 확인하세요.", "검사 설정", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (!File.Exists(input.Vpp))
                {
                    MessageBox.Show(input.Camera + " VPP 파일을 확인하세요.", "검사 설정", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }

            Results.Clear();
            ExportButton.IsEnabled = false;
            RunButton.IsEnabled = false;
            StatusText.Text = "검사 준비 중...";

            _inspectionThread = new Thread(() =>
            {
                try
                {
                    foreach (var input in inputs)
                    {
                        if (_shutdownRequested) break;
                        InspectFolder(input);
                    }
                }
                catch (Exception ex)
                {
                    if (_shutdownRequested)
                        System.Diagnostics.Trace.TraceError("Inspection stopped during shutdown: {0}", ex);
                    Dispatcher.Invoke(() => StatusText.Text = "검사 중단: " + ex.Message);
                }
                finally
                {
                    Dispatcher.Invoke(() =>
                    {
                        if (_shutdownRequested) return;
                        RunButton.IsEnabled = true;
                        ExportButton.IsEnabled = Results.Count > 0;
                        if (StatusText.Text == "검사 준비 중..." || StatusText.Text.StartsWith("CAM"))
                            UpdateSummary();
                    });
                }
            })
            {
                IsBackground = true,
                Name = "BatchInspection"
            };
            _inspectionThread.SetApartmentState(ApartmentState.STA);
            _inspectionThread.Start();
        }

        private void InspectFolder(CameraInput input)
        {
            if (_shutdownRequested) return;

            string[] imagePaths;
            try
            {
                imagePaths = Directory.GetFiles(input.Folder)
                    .Where(path => ImageExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                    .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
            catch (Exception ex)
            {
                AddResult(new InspectionResult
                {
                    Camera = input.Camera,
                    FileName = input.Folder,
                    Result = "ERROR",
                    Detail = ex.Message
                });
                return;
            }

            if (imagePaths.Length == 0)
            {
                AddResult(new InspectionResult
                {
                    Camera = input.Camera,
                    FileName = "",
                    Result = "ERROR",
                    Detail = "지원 이미지 파일이 없습니다."
                });
                return;
            }

            if (_shutdownRequested) return;

            CogToolGroup job = null;
            var ngFolder = Path.Combine(input.Folder, "NG", input.Camera,
                DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N"));
            try
            {
                job = CogSerializer.LoadObjectFromFile(input.Vpp) as CogToolGroup;
                if (job == null)
                    throw new InvalidDataException("VPP에서 CogToolGroup을 불러오지 못했습니다.");

                var analysis = job.Tools["CogDataAnalysisTool1"] as CogDataAnalysisTool;
                var imageConvert = job.Tools["CogImageConvertTool1"] as CogImageConvertTool;
                if (analysis == null || imageConvert == null)
                    throw new InvalidDataException("VPP에 CogDataAnalysisTool1 또는 CogImageConvertTool1이 없습니다.");

                job.AbortRunOnToolFailure = false;
                for (var index = 0; index < imagePaths.Length; index++)
                {
                    if (_shutdownRequested) break;
                    var path = imagePaths[index];
                    try
                    {
                        var imageFile = new CogImageFileTool();
                        imageFile.Operator.Open(path, CogImageFileModeConstants.Read);
                        imageFile.Run();
                        var image = imageFile.OutputImage;
                        if (image == null)
                            throw new InvalidDataException("이미지를 읽지 못했습니다.");

                        if (imageConvert.DataBindings.Contains("InputImage"))
                            imageConvert.DataBindings.Remove("InputImage");
                        imageConvert.InputImage = image;
                        job.Run();

                        var passed = analysis.RunStatus.Result != CogToolResultConstants.Error
                            && analysis.Results != null
                            && analysis.Results.AggregatePass;
                        var detail = (index + 1) + " / " + imagePaths.Length;
                        if (!passed)
                        {
                            var convertedImage = imageConvert.RunStatus.Result == CogToolResultConstants.Error
                                ? null : imageConvert.OutputImage;
                            detail += SaveNgImage(job, analysis, convertedImage, image, ngFolder, path);
                        }
                        AddResult(new InspectionResult
                        {
                            Camera = input.Camera,
                            FileName = Path.GetFileName(path),
                            Result = passed ? "OK" : "NG",
                            Detail = detail
                        });
                    }
                    catch (Exception ex)
                    {
                        AddResult(new InspectionResult
                        {
                            Camera = input.Camera,
                            FileName = Path.GetFileName(path),
                            Result = "ERROR",
                            Detail = ex.Message
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                AddResult(new InspectionResult
                {
                    Camera = input.Camera,
                    FileName = Path.GetFileName(input.Vpp),
                    Result = "ERROR",
                    Detail = ex.Message
                });
            }
            finally
            {
                if (job != null && System.Runtime.InteropServices.Marshal.IsComObject(job))
                    System.Runtime.InteropServices.Marshal.ReleaseComObject(job);
            }
        }

        private static string SaveNgImage(CogToolGroup job, CogDataAnalysisTool analysis,
            ICogImage convertedImage, ICogImage sourceImage, string folder, string sourcePath)
        {
            var graphics = new List<ICogGraphic>();
            string warning = convertedImage == null ? " (변환 이미지가 없어 원본 저장; NG 위치 표시 불가)" : "";
            try
            {
                if (convertedImage != null && analysis.RunStatus.Result != CogToolResultConstants.Error
                    && analysis.Results != null)
                {
                    for (int toolIndex = 0; toolIndex < job.Tools.Count; toolIndex++)
                    {
                        var blobTool = job.Tools[toolIndex] as CogBlobTool;
                        if (blobTool == null || blobTool.RunStatus.Result == CogToolResultConstants.Error
                            || blobTool.Results == null) continue;

                        bool failed = false;
                        for (int i = 0; i < analysis.RunParams.Count && i < analysis.Results.Count; i++)
                        {
                            if (analysis.RunParams[i].Name == blobTool.Name
                                && analysis.Results[i] != null && !analysis.Results[i].Pass)
                            {
                                failed = true;
                                break;
                            }
                        }
                        if (!failed) continue;

                        var blobs = blobTool.Results.GetBlobs(true);
                        if (blobs == null) continue;
                        for (int i = 0; i < blobs.Count; i++)
                        {
                            var boundary = blobs[i].GetBoundary();
                            if (boundary == null) continue;
                            boundary.Color = CogColorConstants.Red;
                            boundary.LineWidthInScreenPixels = 3;
                            graphics.Add(boundary);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                graphics.Clear();
                warning = " (NG 위치 추출 실패: " + ex.Message + ")";
            }

            if (graphics.Count == 0 && warning.Length == 0)
                warning = " (표시할 NG Blob 경계 없음)";

            try
            {
                Directory.CreateDirectory(folder);
                var outputPath = Path.Combine(folder, Path.GetFileName(sourcePath) + ".png");
                using (var container = new Forms.Control())
                using (var display = new CogDisplay())
                {
                    ((System.ComponentModel.ISupportInitialize)display).BeginInit();
                    container.Controls.Add(display);
                    ((System.ComponentModel.ISupportInitialize)display).EndInit();
                    display.Image = convertedImage ?? sourceImage;
                    for (int i = 0; i < graphics.Count; i++)
                        display.StaticGraphics.Add(graphics[i], i.ToString());
                    using (var bitmap = display.CreateContentBitmap(CogDisplayContentBitmapConstants.Image))
                    using (var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write))
                        bitmap.Save(output, ImageFormat.Png);
                }
                return " | NG 이미지: " + outputPath + warning;
            }
            catch (Exception ex)
            {
                return " | NG 이미지 저장 실패: " + ex.Message + warning;
            }
        }

        private void AddResult(InspectionResult result)
        {
            Dispatcher.Invoke(() =>
            {
                Results.Add(result);
                if (!_shutdownRequested)
                    StatusText.Text = result.Camera + " 검사 중: " + result.FileName;
            });
        }

        private void UpdateSummary()
        {
            var ok = Results.Count(result => result.Result == "OK");
            var ng = Results.Count(result => result.Result == "NG");
            var errors = Results.Count(result => result.Result == "ERROR");
            StatusText.Text = "완료 - 전체 " + Results.Count + "건, OK " + ok + "건, NG " + ng + "건, 오류 " + errors + "건";
        }

        private void ExportCsv_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                FileName = "InspectionResults.csv",
                Filter = "CSV 파일 (*.csv)|*.csv",
                AddExtension = true,
                DefaultExt = ".csv"
            };

            if (dialog.ShowDialog() != true) return;

            var lines = new StringBuilder();
            lines.AppendLine("Camera,FileName,Result,Detail");
            foreach (var result in Results)
            {
                lines.AppendLine(string.Join(",", new[]
                {
                    CsvField(result.Camera),
                    CsvField(result.FileName),
                    CsvField(result.Result),
                    CsvField(result.Detail)
                }));
            }
            try
            {
                File.WriteAllText(dialog.FileName, lines.ToString(), new UTF8Encoding(true));
            }
            catch (Exception ex)
            {
                MessageBox.Show("CSV 저장에 실패했습니다.\n" + ex.Message, "저장 오류", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static string CsvField(string value)
        {
            return "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";
        }

        private sealed class CameraInput
        {
            public CameraInput(string camera, string folder, string vpp)
            {
                Camera = camera;
                Folder = folder;
                Vpp = vpp;
            }

            public string Camera { get; private set; }
            public string Folder { get; private set; }
            public string Vpp { get; private set; }
        }
    }
}
