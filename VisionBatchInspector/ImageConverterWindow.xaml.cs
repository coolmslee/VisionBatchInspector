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
            ConversionStatusText.Text = "변환 중...";
            var progress = new Progress<string>(message =>
            {
                LogText.AppendText(message + Environment.NewLine);
                LogText.ScrollToEnd();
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
            ImageFormat format, IProgress<string> progress)
        {
            var result = new ConversionResult();
            var sourceRoot = Path.GetFullPath(source);
            var destinationRoot = Path.GetFullPath(destination);
            var sourcePrefix = sourceRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            ConvertDirectory(sourceRoot, sourcePrefix, destinationRoot, extension, format, progress, result);
            if (result.FilesFound == 0 && result.Errors == 0)
                progress.Report("원본 폴더와 하위 폴더에 BMP 파일이 없습니다.");

            return result;
        }

        private static void ConvertDirectory(string sourceDirectory, string sourcePrefix, string destinationRoot,
            string extension, ImageFormat format, IProgress<string> progress, ConversionResult result)
        {
            string[] files;
            try
            {
                files = Directory.GetFiles(sourceDirectory)
                    .Where(path => string.Equals(Path.GetExtension(path), ".bmp", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
            catch (Exception ex)
            {
                result.Errors++;
                progress.Report("폴더 파일 검색 오류: " + sourceDirectory + " - " + ex.Message);
                files = new string[0];
            }

            foreach (var file in files)
            {
                result.FilesFound++;
                var relativeDirectory = Path.GetDirectoryName(file.Substring(sourcePrefix.Length));
                var outputDirectory = string.IsNullOrEmpty(relativeDirectory)
                    ? destinationRoot
                    : Path.Combine(destinationRoot, relativeDirectory);
                var outputPath = Path.Combine(outputDirectory, Path.GetFileNameWithoutExtension(file) + extension);
                if (File.Exists(outputPath))
                {
                    result.Skipped++;
                    progress.Report("건너뜀 (파일 존재): " + outputPath);
                    continue;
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
                    progress.Report("완료: " + file + " -> " + outputPath);
                }
                catch (Exception ex)
                {
                    result.Errors++;
                    progress.Report("오류: " + file + " - " + ex.Message);
                    if (created)
                    {
                        try
                        {
                            File.Delete(outputPath);
                        }
                        catch (Exception cleanupException)
                        {
                            progress.Report("불완전한 파일 삭제 실패: " + outputPath + " - " + cleanupException.Message);
                        }
                    }
                }
            }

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
                progress.Report("하위 폴더 검색 오류: " + sourceDirectory + " - " + ex.Message);
                return;
            }

            foreach (var subdirectory in subdirectories)
                ConvertDirectory(subdirectory, sourcePrefix, destinationRoot, extension, format, progress, result);
        }

        private sealed class ConversionResult
        {
            public int FilesFound;
            public int Success;
            public int Skipped;
            public int Errors;
        }
    }
}
