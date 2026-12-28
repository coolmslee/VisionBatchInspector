using Cognex.VisionPro;
using Cognex.VisionPro.ImageFile;
using Cognex.VisionPro.ImageProcessing;
using Cognex.VisionPro.ResultsAnalysis;
using Cognex.VisionPro.ToolGroup;
using Microsoft.Win32;
using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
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

        public MainWindow()
        {
            InitializeComponent();
            DataContext = this;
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
                Cam1VppText.Text = dialog.FileName;
            else
                Cam2VppText.Text = dialog.FileName;
        }

        private void RunInspection_Click(object sender, RoutedEventArgs e)
        {
            var inputs = new[]
            {
                new CameraInput("CAM1", Cam1FolderText.Text.Trim(), Cam1VppText.Text),
                new CameraInput("CAM2", Cam2FolderText.Text.Trim(), Cam2VppText.Text)
            };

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
                        InspectFolder(input);
                    }
                }
                catch (Exception ex)
                {
                    Dispatcher.Invoke(() => StatusText.Text = "검사 중단: " + ex.Message);
                }
                finally
                {
                    Dispatcher.Invoke(() =>
                    {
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

            CogToolGroup job = null;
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
                        AddResult(new InspectionResult
                        {
                            Camera = input.Camera,
                            FileName = Path.GetFileName(path),
                            Result = passed ? "OK" : "NG",
                            Detail = (index + 1) + " / " + imagePaths.Length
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

        private void AddResult(InspectionResult result)
        {
            Dispatcher.Invoke(() =>
            {
                Results.Add(result);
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
