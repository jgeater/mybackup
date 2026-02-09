using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace mybackup
{
    public partial class Form1 : Form
    {
        private const string RegistryKeyPath = @"SOFTWARE\MyBackupApp";
        public Form1()
        {
            InitializeComponent();
            LoadPathsFromRegistry();

            string curpath = Directory.GetCurrentDirectory();
            if (curpath.StartsWith(@"\\"))
            {
                MessageBox.Show("This application cannot run from a network path. Please copy it to a local drive and try again.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                Environment.Exit(1);
            }
        }

        private void btnBrowseSource_Click(object sender, EventArgs e)
        {
            using (var fbd = new FolderBrowserDialog())
            {
                if (fbd.ShowDialog() == DialogResult.OK)
                    txtSource.Text = fbd.SelectedPath;
            }
        }

        private void btnBrowseDest_Click(object sender, EventArgs e)
        {
            using (var fbd = new FolderBrowserDialog())
            {
                if (fbd.ShowDialog() == DialogResult.OK)
                    txtDest.Text = fbd.SelectedPath;
            }
        }

        private async void btnBackup_Click(object sender, EventArgs e)
        {
            SavePathsToRegistry();
            if (!IsValidPath(txtSource.Text) || !IsValidPath(txtDest.Text))
            {
                Log("Invalid source or destination path.");
                return;
            }

            progressBar.Value = 0;
            Log("Backup started...");

            string[] files;
            try
            {
                files = Directory.GetFiles(txtSource.Text, "*", SearchOption.AllDirectories);
            }
            catch (Exception ex)
            {
                Log($"Error reading source files: {ex.Message}");
                return;
            }

            if (files.Length == 0)
            {
                Log("No files found to backup.");
                progressBar.Maximum = 1;
                progressBar.Value = 1;
                return;
            }

            progressBar.Maximum = files.Length;

            await Task.Run(() =>
            {
                int processed = 0;
                Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, file =>
                {
                    string relPath = file.Substring(txtSource.Text.Length + 1);
                    string destFile = Path.Combine(txtDest.Text, relPath);

                    if (relPath.IndexOf(@".git\objects", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        Invoke((Action)(() => Log($"Skipped (git object): {relPath}")));
                        int current_file = Interlocked.Increment(ref processed);
                        Invoke((Action)(() => progressBar.Value = current_file));
                        return;
                    }

                    try
                    {
                        var attributes = File.GetAttributes(file);
                        if ((attributes & FileAttributes.System) == FileAttributes.System ||
                            (attributes & FileAttributes.Hidden) == FileAttributes.Hidden)
                        {
                            Invoke((Action)(() => Log($"Skipped (attribute): {relPath} - System/Hidden file")));
                        }
                        else if (!CanReadFile(file))
                        {
                            Invoke((Action)(() => Log($"Skipped (pre-check unauthorized): {file}")));
                        }
                        else
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(destFile));
                            if (!File.Exists(destFile) || File.GetLastWriteTimeUtc(file) > File.GetLastWriteTimeUtc(destFile))
                            {
                                File.Copy(file, destFile, true);
                                Invoke((Action)(() => Log($"Copied: {relPath}")));
                            }
                            else
                            {
                                Invoke((Action)(() => Log($"Skipped: {relPath}")));
                            }
                        }
                    }
                    catch (IOException ex)
                    {
                        Invoke((Action)(() => Log($"Skipped (in use): {relPath} - {ex.Message}")));
                    }
                    catch (UnauthorizedAccessException ex)
                    {
                        Invoke((Action)(() => Log($"Skipped (unauthorized): {file} -> {destFile} - {ex.Message}")));
                    }
                    catch (Exception ex)
                    {
                        Invoke((Action)(() => Log($"Skipped (error): {relPath} - {ex.Message}")));
                    }

                    // Safely increment progress bar from multiple threads
                    int current = Interlocked.Increment(ref processed);
                    Invoke((Action)(() => progressBar.Value = current));
                });
            });

            Log("Backup completed.");
        }

        private void Log(string message)
        {
            lstLog.Items.Add($"{DateTime.Now:HH:mm:ss} {message}");
            lstLog.TopIndex = lstLog.Items.Count - 1;

            string logDir = @"C:\PKGLOG";
            string logFile = Path.Combine(logDir, "mybackup.log");
            const long maxLogSize = 1024 * 1024; // 1MB

            try
            {
                if (!Directory.Exists(logDir))
                    Directory.CreateDirectory(logDir);

                if (File.Exists(logFile) && new FileInfo(logFile).Length > maxLogSize)
                {
                    string archiveName = Path.Combine(logDir, $"mybackup_{DateTime.Now:yyyyMMdd_HHmmss}.log");
                    try
                    {
                        File.Move(logFile, archiveName);
                    }
                    catch (Exception ex)
                    {
                        lstLog.Items.Add($"{DateTime.Now:HH:mm:ss} Log rotation error: {ex.Message}");
                    }
                }

                File.AppendAllText(logFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
            }
            catch (Exception ex)
            {
                lstLog.Items.Add($"{DateTime.Now:HH:mm:ss} Log file error: {ex.Message}");
            }
        }

        private void LoadPathsFromRegistry()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RegistryKeyPath))
            {
                if (key != null)
                {
                    txtSource.Text = key.GetValue("SourcePath", "").ToString();
                    txtDest.Text = key.GetValue("DestPath", "").ToString();
                }
            }
        }

        private void SavePathsToRegistry()
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RegistryKeyPath))
            {
                key.SetValue("SourcePath", txtSource.Text);
                key.SetValue("DestPath", txtDest.Text);
            }
        }

        private bool IsValidPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return false;
            path = path.Trim();
            return Directory.Exists(path);
        }

        private bool CanReadFile(string filePath)
        {
            try
            {
                using (var stream = File.Open(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    // Successfully opened for reading
                    return true;
                }
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
            catch (IOException)
            {
                // File may be in use or locked
                return false;
            }
        }

        private void Form1_Load(object sender, EventArgs e)
        {

        }
    }
}
