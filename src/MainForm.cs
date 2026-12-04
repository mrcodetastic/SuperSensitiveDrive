using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace SuperSecretedDrive
{
    public sealed class MainForm : Form
    {
        private Panel _winFspBanner;
        private LinkLabel _winFspLink;

        private NumericUpDown _numFiles;
        private ComboBox _cmbFilenameType;
        private NumericUpDown _numTotalSize;
        private ComboBox _cmbSizeUnit;
        private ComboBox _cmbContentType;
        private ComboBox _cmbDriveLetter;
        private Button _btnRefreshDrives;

        private Button _btnMountToggle;
        private Button _btnOpenExplorer;

        private Label _lblStatusBadge;
        private Label _lblSummary;
        private Label _lblTelemetry;

        private readonly Timer _statsTimer;
        private VirtualDriveHost _host;

        public MainForm()
        {
            Text = "Super Sensitive Drive (SSD)";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            AutoScaleMode = AutoScaleMode.Font;
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
            BackColor = Color.FromArgb(247, 248, 250);
            ClientSize = new Size(470, 434);

            try
            {
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch
            {
                // Ignore if icon cannot be extracted
            }

            BuildUi();
            PopulateAvailableDriveLetters();
            UpdateWinFspBanner();
            UpdateUiState();

            _statsTimer = new Timer();
            _statsTimer.Interval = 400;
            _statsTimer.Tick += OnStatsTimerTick;

            FormClosing += OnMainFormClosing;
        }

        private void BuildUi()
        {
            int y = 0;

            // Optional WinFsp missing warning banner
            _winFspBanner = new Panel();
            _winFspBanner.Location = new Point(0, 0);
            _winFspBanner.Size = new Size(ClientSize.Width, 42);
            _winFspBanner.BackColor = Color.FromArgb(255, 243, 205);
            _winFspBanner.Visible = false;

            Label bannerText = new Label();
            bannerText.Text = "WinFsp not detected. Install WinFsp to mount drives:";
            bannerText.Location = new Point(14, 12);
            bannerText.AutoSize = true;
            bannerText.ForeColor = Color.FromArgb(102, 77, 3);
            _winFspBanner.Controls.Add(bannerText);

            _winFspLink = new LinkLabel();
            _winFspLink.Text = "winfsp.dev";
            _winFspLink.Location = new Point(342, 12);
            _winFspLink.AutoSize = true;
            _winFspLink.LinkColor = Color.FromArgb(13, 110, 253);
            _winFspLink.LinkClicked += delegate
            {
                try
                {
                    Process.Start(new ProcessStartInfo("https://winfsp.dev/") { UseShellExecute = true });
                }
                catch
                {
                    // Ignore shell launch errors
                }
            };
            _winFspBanner.Controls.Add(_winFspLink);
            Controls.Add(_winFspBanner);

            // Header
            y = 16;
            Label lblTitle = new Label();
            lblTitle.Text = "Super Sensitive Drive";
            lblTitle.Font = new Font("Segoe UI", 14f, FontStyle.Bold, GraphicsUnit.Point);
            lblTitle.ForeColor = Color.FromArgb(24, 30, 41);
            lblTitle.Location = new Point(20, y);
            lblTitle.AutoSize = true;
            Controls.Add(lblTitle);

            Label lblSubtitle = new Label();
            lblSubtitle.Text = "Virtual read-only WinFsp drive with on-the-fly generated fake files";
            lblSubtitle.Font = new Font("Segoe UI", 8.8f, FontStyle.Regular, GraphicsUnit.Point);
            lblSubtitle.ForeColor = Color.FromArgb(100, 110, 125);
            lblSubtitle.Location = new Point(21, y + 28);
            lblSubtitle.AutoSize = true;
            Controls.Add(lblSubtitle);

            // Configuration card
            GroupBox grpConfig = new GroupBox();
            grpConfig.Text = "Virtual Drive Configuration";
            grpConfig.Location = new Point(20, 74);
            grpConfig.Size = new Size(430, 212);
            grpConfig.BackColor = Color.White;
            grpConfig.ForeColor = Color.FromArgb(40, 48, 60);
            Controls.Add(grpConfig);

            int labelX = 16;
            int inputX = 165;
            int rowY = 28;
            int rowStep = 36;

            // 1. Number of files
            grpConfig.Controls.Add(MakeLabel("Number of files:", labelX, rowY + 3));
            _numFiles = new NumericUpDown();
            _numFiles.Location = new Point(inputX, rowY);
            _numFiles.Size = new Size(245, 25);
            _numFiles.Minimum = 1;
            _numFiles.Maximum = 100000;
            _numFiles.Value = 20;
            _numFiles.ThousandsSeparator = true;
            grpConfig.Controls.Add(_numFiles);

            // 2. Filename types
            rowY += rowStep;
            grpConfig.Controls.Add(MakeLabel("Filename types:", labelX, rowY + 3));
            _cmbFilenameType = new ComboBox();
            _cmbFilenameType.Location = new Point(inputX, rowY);
            _cmbFilenameType.Size = new Size(245, 25);
            _cmbFilenameType.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbFilenameType.Items.Add("Fake Private Documents");
            _cmbFilenameType.Items.Add("Random");
            _cmbFilenameType.Items.Add("Mix of Both");
            _cmbFilenameType.SelectedIndex = 0;
            grpConfig.Controls.Add(_cmbFilenameType);

            // 3. Total size + unit dropdown
            rowY += rowStep;
            grpConfig.Controls.Add(MakeLabel("Total size (all files):", labelX, rowY + 3));
            _numTotalSize = new NumericUpDown();
            _numTotalSize.Location = new Point(inputX, rowY);
            _numTotalSize.Size = new Size(165, 25);
            _numTotalSize.DecimalPlaces = 2;
            _numTotalSize.Minimum = 1;
            _numTotalSize.Maximum = 999999;
            _numTotalSize.Value = 20;
            _numTotalSize.ThousandsSeparator = true;
            grpConfig.Controls.Add(_numTotalSize);

            _cmbSizeUnit = new ComboBox();
            _cmbSizeUnit.Location = new Point(inputX + 173, rowY);
            _cmbSizeUnit.Size = new Size(72, 25);
            _cmbSizeUnit.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbSizeUnit.Items.Add("MB");
            _cmbSizeUnit.Items.Add("GB");
            _cmbSizeUnit.Items.Add("TB");
            _cmbSizeUnit.SelectedIndex = 0; // MB default
            grpConfig.Controls.Add(_cmbSizeUnit);

            // 4. Contents type
            rowY += rowStep;
            grpConfig.Controls.Add(MakeLabel("Contents type:", labelX, rowY + 3));
            _cmbContentType = new ComboBox();
            _cmbContentType.Location = new Point(inputX, rowY);
            _cmbContentType.Size = new Size(245, 25);
            _cmbContentType.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbContentType.Items.Add("Totally Random");
            _cmbContentType.Items.Add("Piss Take");
            _cmbContentType.Items.Add("Mix of Both");
            _cmbContentType.SelectedIndex = 2; // Mix of Both default
            grpConfig.Controls.Add(_cmbContentType);

            // 5. Drive letter
            rowY += rowStep;
            grpConfig.Controls.Add(MakeLabel("Drive letter:", labelX, rowY + 3));
            _cmbDriveLetter = new ComboBox();
            _cmbDriveLetter.Location = new Point(inputX, rowY);
            _cmbDriveLetter.Size = new Size(165, 25);
            _cmbDriveLetter.DropDownStyle = ComboBoxStyle.DropDownList;
            grpConfig.Controls.Add(_cmbDriveLetter);

            _btnRefreshDrives = new Button();
            _btnRefreshDrives.Text = "Refresh";
            _btnRefreshDrives.Location = new Point(inputX + 173, rowY - 1);
            _btnRefreshDrives.Size = new Size(72, 26);
            _btnRefreshDrives.UseVisualStyleBackColor = true;
            _btnRefreshDrives.Click += delegate { PopulateAvailableDriveLetters(); };
            grpConfig.Controls.Add(_btnRefreshDrives);

            // Action buttons
            _btnMountToggle = new Button();
            _btnMountToggle.Text = "Mount Read-Only Drive";
            _btnMountToggle.Location = new Point(20, 298);
            _btnMountToggle.Size = new Size(280, 38);
            _btnMountToggle.FlatStyle = FlatStyle.Flat;
            _btnMountToggle.FlatAppearance.BorderSize = 0;
            _btnMountToggle.BackColor = Color.FromArgb(25, 118, 210);
            _btnMountToggle.ForeColor = Color.White;
            _btnMountToggle.Font = new Font("Segoe UI", 10f, FontStyle.Bold, GraphicsUnit.Point);
            _btnMountToggle.Cursor = Cursors.Hand;
            _btnMountToggle.Click += OnMountToggleClick;
            Controls.Add(_btnMountToggle);

            _btnOpenExplorer = new Button();
            _btnOpenExplorer.Text = "Open in Explorer";
            _btnOpenExplorer.Location = new Point(310, 298);
            _btnOpenExplorer.Size = new Size(140, 38);
            _btnOpenExplorer.UseVisualStyleBackColor = true;
            _btnOpenExplorer.Enabled = false;
            _btnOpenExplorer.Click += OnOpenExplorerClick;
            Controls.Add(_btnOpenExplorer);

            // Status panel
            Panel pnlStatus = new Panel();
            pnlStatus.Location = new Point(20, 348);
            pnlStatus.Size = new Size(430, 70);
            pnlStatus.BackColor = Color.White;
            pnlStatus.BorderStyle = BorderStyle.FixedSingle;
            Controls.Add(pnlStatus);

            _lblStatusBadge = new Label();
            _lblStatusBadge.Location = new Point(10, 8);
            _lblStatusBadge.AutoSize = true;
            _lblStatusBadge.Font = new Font("Segoe UI", 8.8f, FontStyle.Bold, GraphicsUnit.Point);
            pnlStatus.Controls.Add(_lblStatusBadge);

            _lblSummary = new Label();
            _lblSummary.Location = new Point(10, 28);
            _lblSummary.Size = new Size(410, 18);
            _lblSummary.Font = new Font("Segoe UI", 8.4f, FontStyle.Regular, GraphicsUnit.Point);
            _lblSummary.ForeColor = Color.FromArgb(80, 90, 105);
            pnlStatus.Controls.Add(_lblSummary);

            _lblTelemetry = new Label();
            _lblTelemetry.Location = new Point(10, 47);
            _lblTelemetry.Size = new Size(410, 18);
            _lblTelemetry.Font = new Font("Segoe UI", 8.2f, FontStyle.Regular, GraphicsUnit.Point);
            _lblTelemetry.ForeColor = Color.FromArgb(110, 120, 135);
            pnlStatus.Controls.Add(_lblTelemetry);
        }

        private static Label MakeLabel(string text, int x, int y)
        {
            Label lbl = new Label();
            lbl.Text = text;
            lbl.Location = new Point(x, y);
            lbl.AutoSize = true;
            lbl.ForeColor = Color.FromArgb(45, 55, 72);
            return lbl;
        }

        private void UpdateWinFspBanner()
        {
            bool installed = WinFspNative.IsWinFspInstalled();
            if (!installed && !_winFspBanner.Visible)
            {
                _winFspBanner.Visible = true;
                int shift = _winFspBanner.Height;
                foreach (Control c in Controls)
                {
                    if (c != _winFspBanner)
                    {
                        c.Top += shift;
                    }
                }
                ClientSize = new Size(ClientSize.Width, ClientSize.Height + shift);
            }
        }

        private void PopulateAvailableDriveLetters()
        {
            string previous = _cmbDriveLetter.SelectedItem as string;
            HashSet<char> used = new HashSet<char>();
            foreach (DriveInfo d in DriveInfo.GetDrives())
            {
                if (!string.IsNullOrEmpty(d.Name))
                {
                    used.Add(char.ToUpperInvariant(d.Name[0]));
                }
            }

            _cmbDriveLetter.Items.Clear();
            int preferredIndex = -1;
            int previousIndex = -1;

            for (char c = 'D'; c <= 'Z'; c++)
            {
                if (!used.Contains(c))
                {
                    string item = c + ":";
                    int idx = _cmbDriveLetter.Items.Add(item);
                    if (item == "S:") preferredIndex = idx;
                    if (item == previous) previousIndex = idx;
                }
            }

            if (_cmbDriveLetter.Items.Count > 0)
            {
                if (previousIndex >= 0) _cmbDriveLetter.SelectedIndex = previousIndex;
                else if (preferredIndex >= 0) _cmbDriveLetter.SelectedIndex = preferredIndex;
                else _cmbDriveLetter.SelectedIndex = _cmbDriveLetter.Items.Count - 1;
            }
        }

        private DriveConfig BuildConfigFromInputs()
        {
            DriveConfig cfg = new DriveConfig();
            cfg.FileCount = (int)_numFiles.Value;

            switch (_cmbFilenameType.SelectedIndex)
            {
                case 0: cfg.FilenameType = FilenameType.FakePrivateDocuments; break;
                case 1: cfg.FilenameType = FilenameType.Random; break;
                default: cfg.FilenameType = FilenameType.MixOfBoth; break;
            }

            cfg.TotalSizeValue = (double)_numTotalSize.Value;
            switch (_cmbSizeUnit.SelectedIndex)
            {
                case 0: cfg.TotalSizeUnit = SizeUnit.MB; break;
                case 1: cfg.TotalSizeUnit = SizeUnit.GB; break;
                default: cfg.TotalSizeUnit = SizeUnit.TB; break;
            }

            switch (_cmbContentType.SelectedIndex)
            {
                case 0: cfg.ContentType = ContentType.TotallyRandom; break;
                case 1: cfg.ContentType = ContentType.PissTake; break;
                default: cfg.ContentType = ContentType.MixOfBoth; break;
            }

            cfg.DriveLetter = (_cmbDriveLetter.SelectedItem as string) ?? "S:";
            cfg.VolumeLabel = "PRIVATESS";
            cfg.Seed = Environment.TickCount ^ Guid.NewGuid().GetHashCode();
            return cfg;
        }

        private void OnMountToggleClick(object sender, EventArgs e)
        {
            if (_host != null && _host.IsMounted)
            {
                UnmountDrive();
                return;
            }

            if (_cmbDriveLetter.SelectedItem == null)
            {
                MessageBox.Show(this, "No available drive letters were found.", "Super Sensitive Drive",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            DriveConfig cfg = BuildConfigFromInputs();
            Cursor = Cursors.WaitCursor;
            try
            {
                _host = new VirtualDriveHost(cfg);
                _host.Mount();
                _statsTimer.Start();
            }
            catch (Exception ex)
            {
                if (_host != null)
                {
                    _host.Dispose();
                    _host = null;
                }
                MessageBox.Show(this, ex.Message, "Failed to Mount Virtual Drive",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                Cursor = Cursors.Default;
                UpdateUiState();
            }
        }

        private void UnmountDrive()
        {
            _statsTimer.Stop();
            if (_host != null)
            {
                try
                {
                    _host.Unmount();
                    _host.Dispose();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Error unmounting drive: " + ex.Message, "Super Sensitive Drive",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                _host = null;
            }
            PopulateAvailableDriveLetters();
            UpdateUiState();
        }

        private void OnOpenExplorerClick(object sender, EventArgs e)
        {
            if (_host == null || !_host.IsMounted) return;
            try
            {
                string path = _host.Config.DriveLetter.TrimEnd('\\') + "\\";
                Process.Start("explorer.exe", path);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not open Explorer: " + ex.Message, "Super Sensitive Drive",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OnStatsTimerTick(object sender, EventArgs e)
        {
            if (_host == null || !_host.IsMounted) return;
            _lblTelemetry.Text = string.Format(
                "Generated on the fly: {0}  ({1:N0} read ops)",
                ByteFormatter.Format(_host.TotalBytesGenerated),
                _host.TotalReadOps);
        }

        private void UpdateUiState()
        {
            bool mounted = (_host != null && _host.IsMounted);

            _numFiles.Enabled = !mounted;
            _cmbFilenameType.Enabled = !mounted;
            _numTotalSize.Enabled = !mounted;
            _cmbSizeUnit.Enabled = !mounted;
            _cmbContentType.Enabled = !mounted;
            _cmbDriveLetter.Enabled = !mounted;
            _btnRefreshDrives.Enabled = !mounted;
            _btnOpenExplorer.Enabled = mounted;

            if (mounted)
            {
                _btnMountToggle.Text = "Unmount Drive (" + _host.Config.DriveLetter + ")";
                _btnMountToggle.BackColor = Color.FromArgb(198, 40, 40);

                _lblStatusBadge.Text = "MOUNTED (READ-ONLY)  •  " + _host.Config.DriveLetter + "\\";
                _lblStatusBadge.ForeColor = Color.FromArgb(27, 127, 60);

                _lblSummary.Text = string.Format(
                    "{0:N0} virtual files  •  {1} apparent size  •  0 B used on disk",
                    _host.Files.Length,
                    ByteFormatter.Format(_host.Config.TotalSizeBytes));

                _lblTelemetry.Text = string.Format(
                    "Generated on the fly: {0}  ({1:N0} read ops)",
                    ByteFormatter.Format(_host.TotalBytesGenerated),
                    _host.TotalReadOps);
            }
            else
            {
                _btnMountToggle.Text = "Mount Read-Only Drive";
                _btnMountToggle.BackColor = Color.FromArgb(25, 118, 210);

                _lblStatusBadge.Text = "STOPPED  •  Ready to mount";
                _lblStatusBadge.ForeColor = Color.FromArgb(100, 110, 125);

                _lblSummary.Text = "Configure your fake files above and click Mount Read-Only Drive.";
                _lblTelemetry.Text = "Files do not exist on disk — contents are synthesized on the fly when read.";
            }
        }

        private void OnMainFormClosing(object sender, FormClosingEventArgs e)
        {
            _statsTimer.Stop();
            if (_host != null)
            {
                try
                {
                    _host.Unmount();
                    _host.Dispose();
                }
                catch
                {
                    // Best-effort cleanup on exit
                }
                _host = null;
            }
        }
    }
}
