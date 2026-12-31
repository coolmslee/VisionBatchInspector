using System;
using System.ComponentModel;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Forms = System.Windows.Forms;

namespace VisionBatchInspector
{
    public partial class ImageConverterWindow : Window
    {
        private bool _converting;

        public ImageConverterWindow()
        {
            InitializeComponent();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (_converting)
            {
                e.Cancel = true;
                MessageBox.Show("변환이 완료된 후 창을 닫을 수 있습니다.", "변환 진행 중",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            base.OnClosing(e);
        }

        private void BrowseSource_Click(object sender, RoutedEventArgs e)
        {
            SelectFolder(SourceFolderText, "변환할 BMP 이미지 폴더 선택", false);
        }

        private void BrowseDestination_Click(object sender, RoutedEventArgs e)
        {
            SelectFolder(DestinationFolderText, "변환된 이미지를 저장할 폴더 선택", true);
        }

        private static void SelectFolder(TextBox textBox, string description, bool allowNewFolder)
        {
            using (var dialog = new Forms.FolderBrowserDialog
            {
                Description = description,
                ShowNewFolderButton = allowNewFolder,
                SelectedPath = textBox.Text
            })
            {
                if (dialog.ShowDialog() == Forms.DialogResult.OK)
                    textBox.Text = dialog.SelectedPath;
            }
        }

        private async void Convert_Click(object sender, RoutedEventArgs e)
        {
            var source = SourceFolderText.Text.Trim();
            var destination = DestinationFolderText.Text.Trim();
            if (!Directory.Exists(source) || !Directory.Exists(destination))
            {
                MessageBox.Show("존재하는 원본 폴더와 저장 폴더를 선택하세요.", "변환 설정",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var formats = new[] { ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.Tiff, ImageFormat.Gif };
            var extensions = new[] { ".jpg", ".png", ".tif", ".gif" };
            var format = formats[FormatCombo.SelectedIndex];
            var extension = extensions[FormatCombo.SelectedIndex];
            _converting = true;
            ConvertButton.IsEnabled = false;
            LogText.Clear();
            ConversionStatusText.Text = "변환 대상 파일 검색 중... · 건너뜀 0 · 오류 0";
            var progress = new Progress<ConversionProgress>(update =>
            {
                if (!string.IsNullOrEmpty(update.Message))
                {
                    LogText.AppendText(update.Message + Environment.NewLine);
                    LogText.ScrollToEnd();
                }

                if (update.Total.HasValue)
                    ConversionStatusText.Text = "변환 성공 " + update.Success + " / 전체 "
                        + update.Total.Value + "개 · 건너뜀 " + update.Skipped + " · 오류 " + update.Errors;
                else
                    ConversionStatusText.Text = "변환 대상 파일 검색 중... · 건너뜀 "
                        + update.Skipped + " · 오류 " + update.Errors;
            });
            try
            {
                var result = await Task.Run(() => ConvertFolder(source, destination, extension, format, progress));
                ConversionStatusText.Text = "완료: 성공 " + result.Success + "건, 건너뜀 " + result.Skipped
                    + "건, 오류 " + result.Errors + "건";
            }
            catch (Exception ex)
            {
                ConversionStatusText.Text = "변환 중단";
                MessageBox.Show("변환을 시작하지 못했습니다.\n" + ex.Message, "변환 오류",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _converting = false;
                ConvertButton.IsEnabled = true;
            }
        }

        private static ConversionResult ConvertFolder(string source, string destination, string extension,
            ImageFormat format, IProgress<ConversionProgress> progress)
        {
            var result = new ConversionResult();
            var sourceRoot = Path.GetFullPath(source);
            var destinationRoot = Path.GetFullPath(destination);
            var sourcePrefix = sourceRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            var files = new System.Collections.Generic.List<string>();
            FindFiles(sourceRoot, files, progress, result);
            result.FilesFound = files.Count;
            progress.Report(new ConversionProgress(result.Success, result.Skipped, result.Errors,
                result.FilesFound, null));

            foreach (var file in files)
                ConvertFile(file, sourcePrefix, destinationRoot, extension, format, progress, result);

            if (result.FilesFound == 0 && result.Errors == 0)
                progress.Report(new ConversionProgress(result.Success, result.Skipped, result.Errors,
                    result.FilesFound,
                    "원본 폴더와 하위 폴더에 BMP 파일이 없습니다."));

            return result;
        }

        private static void FindFiles(string sourceDirectory, System.Collections.Generic.List<string> files,
            IProgress<ConversionProgress> progress, ConversionResult result)
        {
            string[] currentFiles;
            try
            {
                currentFiles = Directory.GetFiles(sourceDirectory)
                    .Where(path => string.Equals(Path.GetExtension(path), ".bmp", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
            catch (Exception ex)
            {
                result.Errors++;
                progress.Report(new ConversionProgress(result.Success, result.Skipped, result.Errors, null,
                    "폴더 파일 검색 오류: " + sourceDirectory + " - " + ex.Message));
                currentFiles = new string[0];
            }

            files.AddRange(currentFiles);

            string[] subdirectories;
            try
            {
                subdirectories = Directory.GetDirectories(sourceDirectory)
                    .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
            catch (Exception ex)
            {
                result.Errors++;
                progress.Report(new ConversionProgress(result.Success, result.Skipped, result.Errors, null,
                    "하위 폴더 검색 오류: " + sourceDirectory + " - " + ex.Message));
                return;
            }

            foreach (var subdirectory in subdirectories)
                FindFiles(subdirectory, files, progress, result);
        }

        private static void ConvertFile(string file, string sourcePrefix, string destinationRoot,
            string extension, ImageFormat format, IProgress<ConversionProgress> progress, ConversionResult result)
        {
            var relativeDirectory = Path.GetDirectoryName(file.Substring(sourcePrefix.Length));
            var outputDirectory = string.IsNullOrEmpty(relativeDirectory)
                ? destinationRoot
                : Path.Combine(destinationRoot, relativeDirectory);
            var outputPath = Path.Combine(outputDirectory, Path.GetFileNameWithoutExtension(file) + extension);
            if (File.Exists(outputPath))
            {
                result.Skipped++;
                progress.Report(new ConversionProgress(result.Success, result.Skipped, result.Errors,
                    result.FilesFound,
                    "건너뜀 (파일 존재): " + outputPath));
                return;
            }

            var created = false;
            try
            {
                Directory.CreateDirectory(outputDirectory);
                using (var image = System.Drawing.Image.FromFile(file))
                using (var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write))
                {
                    created = true;
                    image.Save(output, format);
                }
                result.Success++;
                progress.Report(new ConversionProgress(result.Success, result.Skipped, result.Errors,
                    result.FilesFound,
                    "완료: " + file + " -> " + outputPath));
            }
            catch (Exception ex)
            {
                result.Errors++;
                progress.Report(new ConversionProgress(result.Success, result.Skipped, result.Errors,
                    result.FilesFound,
                    "오류: " + file + " - " + ex.Message));
                if (created)
                {
                    try
                    {
                        File.Delete(outputPath);
                    }
                    catch (Exception cleanupException)
                    {
                        progress.Report(new ConversionProgress(result.Success, result.Skipped, result.Errors,
                            result.FilesFound,
                            "불완전한 파일 삭제 실패: " + outputPath + " - " + cleanupException.Message));
                    }
                }
            }
        }

        private sealed class ConversionResult
        {
            public int FilesFound;
            public int Success;
            public int Skipped;
            public int Errors;
        }

        private sealed class ConversionProgress
        {
            public ConversionProgress(int success, int skipped, int errors, int? total, string message)
            {
                Success = success;
                Skipped = skipped;
                Errors = errors;
                Total = total;
                Message = message;
            }

            public int Success { get; private set; }
            public int Skipped { get; private set; }
            public int Errors { get; private set; }
            public int? Total { get; private set; }
            public string Message { get; private set; }
        }
    }
}
