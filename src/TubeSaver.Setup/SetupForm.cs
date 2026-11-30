using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TubeSaverSetup
{
    /// <summary>One window, three states: options → copying → done.</summary>
    public sealed class SetupForm : Form
    {
        private readonly TextBox _dir;
        private readonly Button _browse;
        private readonly CheckBox _startMenu, _desktop, _launch;
        private readonly Label _intro, _status, _doneText;
        private readonly ProgressBar _bar;
        private readonly Button _primary, _cancel;
        private readonly Panel _optionsPage, _progressPage, _donePage;

        private bool _installing, _done;
        private string _installedDir;

        private readonly bool _register;

        public SetupForm(string initialDir, bool shortcuts = true, bool register = true)
        {
            _register = register;
            var existing = Installer.FindExisting();
            var version = Installer.Version;

            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(560, 380);
            Font = new Font("Segoe UI", 9F);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Text = "VideoDesk Setup";
            BackColor = SystemColors.Window;
            var icon = LoadIcon();
            if (icon != null) Icon = icon;

            // Header
            var header = new Panel { Bounds = new Rectangle(0, 0, 560, 76), BackColor = Color.White };
            var logo = new PictureBox { Bounds = new Rectangle(20, 14, 48, 48), SizeMode = PictureBoxSizeMode.Zoom };
            if (icon != null) logo.Image = new Icon(icon, 48, 48).ToBitmap();
            header.Controls.Add(logo);
            header.Controls.Add(new Label { Text = "VideoDesk", Font = new Font("Segoe UI Semibold", 15F), Bounds = new Rectangle(80, 10, 460, 32), BackColor = Color.White });
            header.Controls.Add(new Label
            {
                Text = existing != null ? $"Version {version} setup · updates version {existing.Value.Version}" : $"Version {version} setup",
                ForeColor = Color.DimGray, Bounds = new Rectangle(82, 44, 460, 20), BackColor = Color.White,
            });
            Controls.Add(header);
            Controls.Add(new Panel { Bounds = new Rectangle(0, 76, 560, 1), BackColor = Color.FromArgb(225, 225, 225) });

            // Page 1: options
            _optionsPage = Page();
            _intro = new Label
            {
                Bounds = new Rectangle(20, 14, 520, 40),
                Text = existing != null
                    ? "VideoDesk is already installed. Setup will update it. Your settings, history and downloaded files are kept."
                    : "VideoDesk downloads YouTube videos and audio on your PC. No ads, no accounts, no analytics.",
            };
            _optionsPage.Controls.Add(_intro);
            _optionsPage.Controls.Add(new Label { Text = "Install folder", Bounds = new Rectangle(20, 60, 520, 18) });
            _dir = new TextBox
            {
                Bounds = new Rectangle(20, 80, 430, 25),
                Text = Installer.NormalizeDir(initialDir ?? existing?.Dir ?? Installer.DefaultDir),
            };
            _optionsPage.Controls.Add(_dir);
            _browse = new Button { Text = "Browse…", Bounds = new Rectangle(458, 79, 82, 27) };
            _browse.Click += (_, __) => Browse();
            _optionsPage.Controls.Add(_browse);
            _startMenu = new CheckBox { Text = "Add VideoDesk to the Start menu", Checked = shortcuts, Bounds = new Rectangle(20, 116, 520, 22) };
            _desktop = new CheckBox { Text = "Create a desktop shortcut", Checked = shortcuts, Bounds = new Rectangle(20, 140, 520, 22) };
            _optionsPage.Controls.Add(_startMenu);
            _optionsPage.Controls.Add(_desktop);
            _optionsPage.Controls.Add(new Label
            {
                Bounds = new Rectangle(20, 172, 520, 36),
                ForeColor = Color.DimGray,
                Text = "Needs about 100 MB and no admin rights. If this PC doesn't have ffmpeg and deno, VideoDesk downloads them the first time it starts.",
            });
            _optionsPage.Controls.Add(new Label
            {
                Bounds = new Rectangle(20, 214, 520, 20),
                Text = "Only download videos you own or have permission to use.",
            });

            // Page 2: progress
            _progressPage = Page();
            _status = new Label { Bounds = new Rectangle(20, 70, 520, 20), Text = "Preparing…" };
            _bar = new ProgressBar { Bounds = new Rectangle(20, 96, 520, 20), Minimum = 0, Maximum = 100 };
            _progressPage.Controls.Add(new Label { Text = "Installing VideoDesk…", Font = new Font("Segoe UI Semibold", 11F), Bounds = new Rectangle(20, 24, 520, 26) });
            _progressPage.Controls.Add(_status);
            _progressPage.Controls.Add(_bar);

            // Page 3: done
            _donePage = Page();
            _donePage.Controls.Add(new Label { Text = "VideoDesk is installed.", Font = new Font("Segoe UI Semibold", 11F), Bounds = new Rectangle(20, 24, 520, 26) });
            _doneText = new Label { Bounds = new Rectangle(20, 58, 520, 56) };
            _donePage.Controls.Add(_doneText);
            _launch = new CheckBox { Text = "Start VideoDesk now", Checked = true, Bounds = new Rectangle(20, 122, 520, 22) };
            _donePage.Controls.Add(_launch);

            // Button bar
            var bar = new Panel { Bounds = new Rectangle(0, 320, 560, 60), BackColor = SystemColors.Control };
            _primary = new Button { Text = existing != null ? "Update" : "Install", Bounds = new Rectangle(352, 15, 96, 30) };
            _cancel = new Button { Text = "Cancel", Bounds = new Rectangle(456, 15, 84, 30), DialogResult = DialogResult.Cancel };
            _primary.Click += async (_, __) => await PrimaryAsync();
            bar.Controls.Add(_primary);
            bar.Controls.Add(_cancel);
            Controls.Add(bar);
            AcceptButton = _primary;
            CancelButton = _cancel;

            _optionsPage.Visible = true;
            ActiveControl = _primary;
            ResumeLayout(false);

            if (!Installer.HasPayload)
            {
                _intro.Text = "This Setup was built without the VideoDesk files. Build it with build.ps1 -Installer.";
                _intro.ForeColor = Color.Firebrick;
                _primary.Enabled = false;
            }
        }

        private Panel Page()
        {
            var p = new Panel { Bounds = new Rectangle(0, 77, 560, 243), Visible = false, BackColor = SystemColors.Window };
            Controls.Add(p);
            return p;
        }

        private static Icon LoadIcon()
        {
            try
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
                    return s == null ? Icon.ExtractAssociatedIcon(Application.ExecutablePath) : new Icon(s, 256, 256);
            }
            catch { return null; }
        }

        private void ShowPage(Panel page)
        {
            foreach (var p in new[] { _optionsPage, _progressPage, _donePage }) p.Visible = p == page;
        }

        private void Browse()
        {
            using (var dialog = new FolderBrowserDialog
            {
                Description = "Choose where to install VideoDesk. Setup puts it in a VideoDesk folder inside the folder you pick.",
                ShowNewFolderButton = true,
            })
            {
                try
                {
                    var current = Installer.NormalizeDir(_dir.Text);
                    var parent = Path.GetDirectoryName(current);
                    if (Directory.Exists(current)) dialog.SelectedPath = current;
                    else if (parent != null && Directory.Exists(parent)) dialog.SelectedPath = parent;
                }
                catch { }
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    _dir.Text = Installer.NormalizeDir(dialog.SelectedPath);
            }
        }

        private async Task PrimaryAsync()
        {
            if (_done)
            {
                if (_launch.Checked)
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(Path.Combine(_installedDir, Installer.ExeName))
                        {
                            WorkingDirectory = _installedDir,
                            UseShellExecute = true,
                        });
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(this, "Couldn't start VideoDesk: " + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
                Close();
                return;
            }

            string dir;
            try { dir = Installer.NormalizeDir(_dir.Text); }
            catch
            {
                MessageBox.Show(this, "That isn't a valid folder.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            _dir.Text = dir;

            if (Installer.HasForeignFiles(dir) &&
                MessageBox.Show(this, dir + "\n\nThis folder already has other files in it. Install VideoDesk there anyway?",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;

            var running = Installer.RunningFrom(dir);
            var appRunning = running.Any(p => p.ProcessName.Equals("VideoDesk", StringComparison.OrdinalIgnoreCase));
            foreach (var p in running) p.Dispose();
            if (appRunning &&
                MessageBox.Show(this, "VideoDesk is running. Setup will close it, and any downloads in progress will stop.\n\nContinue?",
                    Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                return;

            var options = new InstallOptions
            {
                Dir = dir,
                StartMenuShortcut = _startMenu.Checked,
                DesktopShortcut = _desktop.Checked,
                RegisterApp = _register,
            };

            _installing = true;
            _primary.Enabled = false;
            _cancel.Enabled = false;
            ShowPage(_progressPage);

            var lastPercent = -1;
            var lastText = "";
            void Report(int percent, string text)
            {
                if (percent == lastPercent && text == lastText) return;
                lastPercent = percent;
                lastText = text;
                BeginInvoke((Action)(() => { _bar.Value = Math.Max(0, Math.Min(100, percent)); _status.Text = text; }));
            }

            try
            {
                await Task.Run(() => Installer.Install(options, Report));
                _installedDir = dir;
                _done = true;
                var where = options.StartMenuShortcut && options.DesktopShortcut ? "in the Start menu and on your desktop"
                    : options.StartMenuShortcut ? "in the Start menu"
                    : options.DesktopShortcut ? "on your desktop"
                    : "in " + dir;
                _doneText.Text = "You'll find VideoDesk " + where + ". Downloads are saved to your Downloads\\VideoDesk folder " +
                                 "(change it in Settings)." +
                                 (options.RegisterApp ? " To remove VideoDesk, use Windows Settings → Apps." : "");
                ShowPage(_donePage);
                _primary.Text = "Finish";
                _primary.Enabled = true;
                _cancel.Visible = false;
                _primary.Focus();
            }
            catch (Exception ex)
            {
                ShowPage(_optionsPage);
                _primary.Enabled = true;
                _cancel.Enabled = true;
                MessageBox.Show(this, "VideoDesk couldn't be installed.\n\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _installing = false;
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_installing) e.Cancel = true; // half-copied files are worse than waiting a few seconds
            base.OnFormClosing(e);
        }
    }
}
