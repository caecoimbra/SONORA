using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Sonora
{
    public sealed partial class StudioForm
    {
        private Label recordingDestination;
        private Button chooseRecordingFolder, lastTakeButton;
        private readonly ToolTip recordingPathTip = new ToolTip();
        private string recordingLocationLoadError;
        private string displayedCompletedTake;

        private static string RecordingFolderPreference
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SONORA", "recording-folder.txt");
            }
        }

        private string LoadRecordingFolder()
        {
            string defaultFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "SONORA", "Gravacoes");
            try
            {
                string saved = File.ReadAllText(RecordingFolderPreference).Trim();
                if (!Path.IsPathRooted(saved)) throw new IOException("O destino salvo não é um caminho absoluto.");
                return Path.GetFullPath(saved);
            }
            catch (FileNotFoundException) { return defaultFolder; }
            catch (DirectoryNotFoundException) { return defaultFolder; }
            catch (Exception ex)
            {
                if (!(ex is IOException) && !(ex is UnauthorizedAccessException) &&
                    !(ex is ArgumentException) && !(ex is NotSupportedException)) throw;
                recordingLocationLoadError = "Não foi possível carregar a pasta salva. Nesta sessão, o destino é " +
                    defaultFolder + ". " + ex.Message;
                return defaultFolder;
            }
        }

        private void RefreshRecordingLocation()
        {
            if (recordingDestination == null) return;
            recordingDestination.Text = recordingFolder;
            recordingDestination.AccessibleName = "Pasta de gravação: " + recordingFolder;
            recordingPathTip.SetToolTip(recordingDestination, recordingFolder);
            bool recording = engine.IsRecording;
            chooseRecordingFolder.Enabled = !recording;
            string completed = engine.LastRecording;
            bool saved = !recording && !String.IsNullOrEmpty(completed) && File.Exists(completed);
            lastTakeButton.Enabled = saved;
            if (saved && displayedCompletedTake != completed)
            {
                displayedCompletedTake = completed;
                session.Text = "Salvos · voz original + efeitos";
            }
            if (info != null && recordingLocationLoadError != null)
            {
                info.Text = recordingLocationLoadError;
                recordingLocationLoadError = null;
            }
        }

        private void ChooseRecordingFolder(object sender, EventArgs args)
        {
            if (engine.IsRecording) return;
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = "Escolha a pasta para a voz original e a voz com efeitos";
                dialog.SelectedPath = recordingFolder;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                recordingFolder = Path.GetFullPath(dialog.SelectedPath);
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(RecordingFolderPreference));
                File.WriteAllText(RecordingFolderPreference, recordingFolder);
                info.Text = "As próximas tomadas serão salvas em " + recordingFolder;
            }
            catch (Exception ex)
            {
                if (!(ex is IOException) && !(ex is UnauthorizedAccessException)) throw;
                ShowError("A pasta foi escolhida para esta sessão, mas não foi possível salvar a preferência. " + ex.Message);
            }
            RefreshRecordingLocation();
        }

        private void OpenRecordingFolder(object sender, EventArgs args)
        {
            try
            {
                Directory.CreateDirectory(recordingFolder);
                Process.Start("explorer.exe", "\"" + recordingFolder + "\"");
            }
            catch (Exception ex) { ShowError("Não foi possível abrir a pasta de gravações. " + ex.Message); }
        }

        private void LocateLastTake(object sender, EventArgs args)
        {
            string path = engine.LastRecording;
            if (engine.IsRecording || String.IsNullOrEmpty(path) || !File.Exists(path))
            {
                RefreshRecordingLocation();
                return;
            }
            try { Process.Start("explorer.exe", "/select,\"" + Path.GetFullPath(path) + "\""); }
            catch (Exception ex) { ShowError("Não foi possível localizar a última tomada. " + ex.Message); }
        }
    }
}
