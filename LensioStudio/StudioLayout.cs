using System;
using System.Drawing;
using System.Windows.Forms;

namespace ApexCam
{
    internal sealed class StudioMenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Color.FromArgb(17,23,39); } }
        public override Color MenuItemSelected { get { return Color.FromArgb(34,45,68); } }
        public override Color MenuItemBorder { get { return Color.FromArgb(66,105,235); } }
        public override Color MenuBorder { get { return Color.FromArgb(48,61,85); } }
        public override Color SeparatorDark { get { return Color.FromArgb(48,61,85); } }
        public override Color SeparatorLight { get { return Color.FromArgb(48,61,85); } }
    }

    internal sealed class StudioMenuRenderer : ToolStripProfessionalRenderer
    {
        private static readonly Color Background = Color.FromArgb(17,23,39);
        private static readonly Color Muted = Color.FromArgb(157,164,175);
        public StudioMenuRenderer() : base(new StudioMenuColors()) { RoundedEdges=false; }
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) {
            using(var brush=new SolidBrush(Background)) e.Graphics.FillRectangle(brush,e.AffectedBounds);
        }
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) {
            using(var brush=new SolidBrush(Background)) e.Graphics.FillRectangle(brush,e.AffectedBounds);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) {
            e.TextColor=e.Item.Enabled ? Color.FromArgb(235,238,243) : Muted;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) {
            e.ArrowColor=e.Item.Enabled ? Color.FromArgb(210,218,228) : Muted;
            base.OnRenderArrow(e);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e) {
            var rect=new Rectangle(1,1,Math.Max(0,e.Item.Width-2),Math.Max(0,e.Item.Height-2));
            using(var brush=new SolidBrush(e.Item.Selected && e.Item.Enabled ? Color.FromArgb(42,55,83) : Background))
                e.Graphics.FillRectangle(brush,rect);
        }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) {
            var r=e.ImageRectangle;
            using(var pen=new Pen(Color.FromArgb(56,189,248),2f)) {
                e.Graphics.DrawLines(pen,new [] { new Point(r.Left+2,r.Top+r.Height/2),
                    new Point(r.Left+r.Width/2-1,r.Bottom-3),new Point(r.Right-2,r.Top+3) });
            }
        }
    }

    internal sealed class StudioButton : Button
    {
        private bool hovered,pressed;
        public int DragInsertionEdge;
        public StudioButton(){SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);}
        protected override void OnMouseEnter(EventArgs e){hovered=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){hovered=pressed=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnMouseDown(MouseEventArgs e){pressed=true;Invalidate();base.OnMouseDown(e);}
        protected override void OnMouseUp(MouseEventArgs e){pressed=false;Invalidate();base.OnMouseUp(e);}
        protected override void OnPaint(PaintEventArgs e) {
            if(Width<3||Height<3)return;
            e.Graphics.Clear(Parent==null?BackColor:Parent.BackColor);
            e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            Color fill=!Enabled?Color.FromArgb(26,34,52):pressed?ControlPaint.Dark(BackColor,.15f):hovered?ControlPaint.Light(BackColor,.14f):BackColor;
            using(var path=LensioBrand.Rounded(new RectangleF(.5f,.5f,Width-1,Height-1),6))
            using(var brush=new SolidBrush(fill))using(var pen=new Pen(Focused?Color.FromArgb(142,165,255):Color.FromArgb(57,71,97))) {
                e.Graphics.FillPath(brush,path);e.Graphics.DrawPath(pen,path);
            }
            TextRenderer.DrawText(e.Graphics,Text,Font,new Rectangle(4,1,Math.Max(0,Width-8),Height-2),Enabled?ForeColor:Color.FromArgb(143,154,177),
                (TextAlign==ContentAlignment.MiddleLeft?TextFormatFlags.Left:TextFormatFlags.HorizontalCenter)|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
            if(DragInsertionEdge!=0)using(var marker=new Pen(Color.FromArgb(151,187,255),3))e.Graphics.DrawLine(marker,3,DragInsertionEdge<0?2:Height-3,Width-3,DragInsertionEdge<0?2:Height-3);
            if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(e.Graphics,new Rectangle(4,4,Width-8,Height-8),ForeColor,fill);
        }
    }

    public partial class MainForm
    {
        private SplitContainer studioSplit;
        private StatusStrip studioStatus;
        private ToolStripStatusLabel streamStatus;
        private ContextMenuStrip sourceContextMenu;
        private Form sourcePropertiesWindow;
        private int previewRefreshPending;
        private bool arrangingDocks;
        private bool docksHidden = false;
        private int sourcePage;
        private int sourcePageSize = 1;
        private bool refreshingSources;
        private Button sourcePrevious, sourceNext;
        private readonly ToolTip sourceToolTips = new ToolTip { ShowAlways = true };

        private void InitializeStudioLayout()
        {
            SuspendLayout();
            AutoScaleMode = AutoScaleMode.Dpi;
            MinimumSize = new Size(640, 480);
            Rectangle screen = Screen.FromControl(this).WorkingArea;
            Size = new Size(Math.Min(1280, screen.Width), Math.Min(760, screen.Height));
            Font = new Font("Segoe UI", 9f);
            txtPhoneIp.Visible = btnConnectPhone.Visible = panelTelemetry.Visible = false;
            lblIpAddress.Visible = lblStatusPill.Visible = false;
            lblBrand.ForeColor = ColorTextPrimary;
            topBarPanel.Paint+=(sender,e)=>LensioBrand.DrawLogo(e.Graphics,new Rectangle(10,3,30,30));
            Shown+=(sender,e)=>{try{int dark=1,round=2;DwmSetWindowAttribute(Handle,20,ref dark,4);DwmSetWindowAttribute(Handle,33,ref round,4);}catch{}};
            quickBarPanel.Visible = false;
            topBarPanel.Height = 64;
            studioStatus = new StatusStrip {
                Dock = DockStyle.None, AutoSize = false, Height = 26,
                BackColor = ColorHeaderBg, ForeColor = ColorTextSecondary,
                SizingGrip = false, ShowItemToolTips = true, Renderer = new StudioMenuRenderer()
            };
            streamStatus = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft,Visible=false };
            var panels = new ToolStripDropDownButton("Panels") {ToolTipText="Jump to a panel."};
            panels.DropDownItems.Add("Sources", null, (s,e) => lbSources.Focus());
            panels.DropDownItems.Add("Filters", null, (s,e) => cbPresets.Focus());
            panels.DropDownItems.Add("Camera / Audio", null, (s,e) => btnRes720p.Focus());

            var actions = new ToolStripDropDownButton("Image") {ToolTipText="Preview and alignment tools."};
            actions.DropDownItems.Add("Mirror", null, (s,e) => { mirrorH = !mirrorH; });
            actions.DropDownItems.Add("Flip", null, (s,e) => { flipV = !flipV; });
            var snap=new ToolStripMenuItem("Magnetic snapping (Alt to bypass)"){CheckOnClick=true,Checked=snapToCenter};
            snap.CheckedChanged+=(s,e)=>{snapToCenter=snap.Checked;CommitSceneEdit();};
            actions.DropDownOpening+=(s,e)=>snap.Checked=snapToCenter;
            actions.DropDownItems.Add(snap);
            actions.DropDownItems.Add("Save snapshot", null, OnTakeSnapshot);
            actions.DropDownItems.Add("Fullscreen (F11)", null, (s,e) => ToggleFullscreen());
            studioStatus.Items.Add(panels);
            studioStatus.Items.Add(actions);
            studioStatus.Items.Add(streamStatus);
            topBarPanel.Controls.Add(studioStatus);

            studioSplit = new SplitContainer {
                Dock = DockStyle.Fill, Orientation = Orientation.Horizontal,
                BackColor = ColorBgObsidian, SplitterWidth = 4,
                Size = new Size(1000,600), SplitterDistance = 400,
                Panel1MinSize = 190, Panel2MinSize = 170, IsSplitterFixed = true
            };
            previewStage.Dock = DockStyle.Fill;
            previewStage.Padding = new Padding(4);
            dockControls.Dock = DockStyle.Right;
            dockControls.Width = 260;
            studioSplit.Panel1.Controls.Add(previewStage);
            studioSplit.Panel1.Controls.Add(dockControls);
            bottomDocksPanel.Dock = DockStyle.Fill;
            studioSplit.Panel2.Controls.Add(bottomDocksPanel);
            Controls.Add(studioSplit);
            studioSplit.BringToFront();

            dockProperties.Visible = false;
            propContentPanel.Dock = DockStyle.Fill;
            propContentPanel.AutoScroll = filterContent.AutoScroll = ctrlContent.AutoScroll = false;
            ApplyStudioControlStyle(this);
            ApplyMenuTheme(studioStatus);
            ApplyMenuTheme(menuAddSource);
            ApplyMenuTheme(trayMenu);
            InitializeSourceMenu();
            InitializeCameraPicker();
            InitializeDeviceComposition();
            Disposed += (s,e) => sourceToolTips.Dispose();
            sourcePrevious = CreateModernButton("<", ColorButtonDark, 0, 2, 22, 22);
            sourceNext = CreateModernButton(">", ColorButtonDark, 0, 2, 22, 22);
            InitializeControlHints();
            dockSources.Controls.Add(sourcePrevious); dockSources.Controls.Add(sourceNext);
            sourcePrevious.Click += (s,e) => { selectedLayer = null; sourcePage--; RefreshSourcesList(); };
            sourceNext.Click += (s,e) => { selectedLayer = null; sourcePage++; RefreshSourcesList(); };
            Resize += (s,e) => { LayoutStudioHeader(); LayoutStudioDocks(); };
            studioSplit.SizeChanged += (s,e) => LayoutStudioDocks();
            RefreshStudioStatus();
            ResumeLayout(true);
            LayoutStudioHeader();
            LayoutStudioDocks();
        }

        private void InitializeControlHints()
        {
            sourceToolTips.SetToolTip(btnQuickVcam, "Send the scene to LensioCam.");
            sourceToolTips.SetToolTip(btnTopUpdate, "Check GitHub for updates.");
            sourceToolTips.SetToolTip(lbSources, "Select a source. Right-click for properties.");
            sourceToolTips.SetToolTip(sourcePrevious, "Previous sources page.");
            sourceToolTips.SetToolTip(sourceNext, "Next sources page.");
            sourceToolTips.SetToolTip(cbPresets, "Choose a camera filter.");
            sourceToolTips.SetToolTip(btnAutoMode, "Adjust image levels automatically.");
            sourceToolTips.SetToolTip(tbExposure, "Adjust camera exposure in the scene.");
            sourceToolTips.SetToolTip(tbBrightness, "Lighten or darken the image.");
            sourceToolTips.SetToolTip(tbContrast, "Adjust the difference between light and dark.");
            sourceToolTips.SetToolTip(tbSaturation, "Adjust color intensity.");
            sourceToolTips.SetToolTip(btnResetF, "Restore default filters.");
            sourceToolTips.SetToolTip(btnRes720p, "Set video resolution to 720p.");
            sourceToolTips.SetToolTip(btnRes1080p, "Set video resolution to 1080p.");
            sourceToolTips.SetToolTip(cameraPicker, "Choose a camera lens.");
            sourceToolTips.SetToolTip(tbZoom, "Zoom the selected camera.");
            sourceToolTips.SetToolTip(btnTorch, "Toggle the phone flashlight.");
            sourceToolTips.SetToolTip(btnUsb, "Connect an Android phone over USB.");
        }

        private void BuildStudioDocks()
        {
            bottomDocksPanel = new Panel { BackColor = ColorBgObsidian, Padding = new Padding(0) };
            dockSources = CreateDockContainer("SOURCES", 0, 250);
            dockProperties = CreateDockContainer("PROPERTIES", 1, 400);
            dockFilters = CreateDockContainer("VIDEO FILTERS", 2, 600);
            dockControls = CreateDockContainer("CAMERA AND AUDIO", 3, 260);
            BuildDockSourcesContent();
            BuildDockPropertiesContent();
            BuildDockFiltersContent();
            BuildDockControlsContent();
            bottomDocksPanel.Controls.Add(dockSources);
            bottomDocksPanel.Controls.Add(dockFilters);
            bottomDocksPanel.Resize += (s,e) => LayoutStudioDocks();
        }

        private void InitializeSourceMenu()
        {
            sourceContextMenu = new ContextMenuStrip {
                BackColor = ColorHeaderBg, ForeColor = ColorTextPrimary,
                Renderer = new StudioMenuRenderer(), ShowImageMargin = false
            };
            sourceContextMenu.Items.Add("Properties...", null, (s,e) => ShowSourceProperties());
            sourceContextMenu.Items.Add("Show / hide", null, (s,e) => {
                if (selectedLayer == null) return;
                selectedLayer.Visible = !selectedLayer.Visible; RefreshSourcesList();
            });
            sourceContextMenu.Items.Add("Remove", null, (s,e) => {
                if (selectedLayer == null) return;
                RemoveSource(selectedLayer); selectedLayer = null; RefreshSourcesList();
            });
            InitializeSourceEditing();
            ApplyMenuTheme(sourceContextMenu);
            lbSources.MouseDown += (s,e) => {
                if (e.Button != MouseButtons.Right) return;
                int index = lbSources.IndexFromPoint(e.Location);
                if (index < 0) return;
                lbSources.SelectedIndex = index;
                sourceContextMenu.Show(lbSources, e.Location);
            };
            lbSources.DoubleClick += (s,e) => ShowSourceProperties();
            lbSources.KeyDown += (s,e) => {
                if (e.KeyCode == Keys.Enter) { ShowSourceProperties(); e.Handled = true; }
                if (e.KeyCode == Keys.Apps && selectedLayer != null) sourceContextMenu.Show(lbSources, new Point(8,8));
            };
        }

        private void ShowSourceProperties()
        {
            if(selectedLayer==null)return;
            using(var dialog=new Form{
                Text="Source properties",StartPosition=FormStartPosition.CenterParent,
                ClientSize=new Size(440,370),FormBorderStyle=FormBorderStyle.FixedDialog,
                BackColor=ColorCardBg,ForeColor=ColorTextPrimary,ShowInTaskbar=false,MaximizeBox=false,MinimizeBox=false,Font=new Font("Segoe UI",9f)
            }){
                sourcePropertiesWindow=dialog;
                var footer=new Panel{Dock=DockStyle.Bottom,Height=48,BackColor=ColorHeaderBg};
                var close=CreateModernButton("Done",ColorAccentCyan,0,0,92,29);close.DialogResult=DialogResult.OK;
                footer.Controls.Add(close);footer.Resize+=(s,e)=>close.SetBounds(Math.Max(12,footer.ClientSize.Width-106),9,92,29);
                propContentPanel.Dock=DockStyle.Fill;propContentPanel.Visible=true;
                dialog.Controls.Add(propContentPanel);dialog.Controls.Add(footer);
                UpdatePropertiesDock();
                int preferred=propContentPanel.Tag is int?(int)propContentPanel.Tag:300;
                int maximum=Math.Max(300,Screen.FromControl(this).WorkingArea.Height-52);
                dialog.ClientSize=new Size(440,Math.Min(preferred+footer.Height,maximum));
                LayoutPropertiesContent();StyleSourceDialog(dialog);footer.BackColor=ColorHeaderBg;close.BackColor=ColorAccentCyan;
                dialog.AcceptButton=close;dialog.CancelButton=close;
                dialog.Shown+=(s,e)=>{
                    try{int dark=1,caption=ColorTranslator.ToWin32(ColorHeaderBg),text=ColorTranslator.ToWin32(ColorTextPrimary),border=ColorTranslator.ToWin32(ColorCardBorder);
                        DwmSetWindowAttribute(dialog.Handle,20,ref dark,sizeof(int));DwmSetWindowAttribute(dialog.Handle,19,ref dark,sizeof(int));
                        DwmSetWindowAttribute(dialog.Handle,35,ref caption,sizeof(int));DwmSetWindowAttribute(dialog.Handle,36,ref text,sizeof(int));DwmSetWindowAttribute(dialog.Handle,34,ref border,sizeof(int));
                    }catch{}
                    LayoutPropertiesContent();
                };
                dialog.Resize+=(s,e)=>LayoutPropertiesContent();
                try{dialog.ShowDialog(this);}
                finally{dialog.Controls.Remove(propContentPanel);propContentPanel.Dock=DockStyle.None;dockProperties.Controls.Add(propContentPanel);propContentPanel.Visible=false;sourcePropertiesWindow=null;}
            }
        }

        private void ApplyMenuTheme(ToolStrip strip)
        {
            if(strip==null) return;
            strip.Renderer=new StudioMenuRenderer();
            strip.BackColor=ColorHeaderBg;
            strip.ForeColor=ColorTextPrimary;
            foreach(ToolStripItem item in strip.Items) {
                item.ForeColor=ColorTextPrimary;
                var dropdown=item as ToolStripDropDownItem;
                if(dropdown!=null) ApplyMenuTheme(dropdown.DropDown);
            }
        }

        private void ApplyStudioControlStyle(Control parent)
        {
            foreach (Control control in parent.Controls) {
                var track = control as TrackBar;
                if (track != null) { track.AutoSize = false; track.Height = 24; track.TickStyle = TickStyle.None; }
                var button = control as Button;
                if (button != null) { button.AutoEllipsis = true; button.UseMnemonic = false; }
                ApplyStudioControlStyle(control);
            }
        }

        private void LayoutStudioHeader()
        {
            if (studioStatus == null) return;
            int w = topBarPanel.ClientSize.Width;
            topBarPanel.Height = 64;
            lblBrand.SetBounds(46,7,140,24);
            btnTopUpdate.SetBounds(Math.Max(150,w-298),5,180,26);
            btnQuickVcam.SetBounds(Math.Max(258,w-112),5,102,26);
            studioStatus.SetBounds(6,35,Math.Max(100,w-12),25);
            quickBarPanel.Visible = false;
        }

        private void LayoutStudioDocks()
        {
            if (studioSplit == null || arrangingDocks || WindowState == FormWindowState.Minimized) return;
            arrangingDocks = true;
            try {
                int w = bottomDocksPanel.ClientSize.Width;
                if (!isFullscreen && studioSplit.Height >= 364) {
                    int bottom = Math.Min(194, Math.Max(170,studioSplit.Height / 3));
                    studioSplit.SplitterDistance = Math.Max(190,studioSplit.Height-bottom-4);
                }
                dockControls.Width = ClientSize.Width < 850 ? 236 : 270;
                int sourceW = Math.Max(182,Math.Min(300,w/4));
                dockSources.SetBounds(4,0,sourceW-4,bottomDocksPanel.Height);
                dockFilters.SetBounds(sourceW+4,0,Math.Max(100,w-sourceW-8),bottomDocksPanel.Height);
                if (sourcePrevious != null) {
                    sourcePrevious.Left = dockSources.Width-52;
                    sourceNext.Left = dockSources.Width-28;
                    RefreshSourcesList();
                    foreach(Control bar in dockSources.Controls) {
                        if(bar is Panel && bar.Dock == DockStyle.Bottom) {
                            bar.Height = 60;
                            string[] labels = { "Add", "Remove", "Up", "Down", selectedLayer != null && !selectedLayer.Visible ? "Show" : "Hide" };
                            string[] hints = { "Add an image, text, clock or color source", "Remove the selected source",
                                "Move selected source in front of other sources", "Move selected source behind other sources",
                                "Show or hide the selected source" };
                            int i = 0, width = bar.ClientSize.Width;
                            foreach(Control button in bar.Controls) {
                                button.Text = labels[i];
                                sourceToolTips.SetToolTip(button,hints[i]);
                                if(i<2) button.SetBounds(i*(width/2),2,width/2-3,26);
                                else button.SetBounds((i-2)*(width/3),31,width/3-3,26);
                                button.Enabled = i == 0 || (selectedLayer != null && selectedLayer.Type!=SourceType.Camera);
                                i++;
                            }
                        }
                    }
                }
                RefreshSourcesList();
                LayoutDockFilters();
                LayoutDockControls();
            } finally { arrangingDocks = false; }
        }

        private void PlaceSlider(Label title, TrackBar track, Label value, int x, int y, int w)
        {
            title.AutoSize = false; title.SetBounds(x,y,Math.Max(65,w-35),16);
            value.SetBounds(x+w-34,y,34,16);
            track.AutoSize = false; track.TickStyle = TickStyle.None;
            track.SetBounds(x,y+16,w,22);
        }

        private void LayoutDockFilters()
        {
            if (tbSaturation == null || btnResetF == null) return;
            int w = Math.Max(200,filterContent.ClientSize.Width-8);
            int half = (w-8)/2;
            lblPreset.Visible = false;
            cbPresets.SetBounds(4,0,half,24);
            btnAutoMode.SetBounds(12+half,0,half,24);
            PlaceSlider(lblExposureTitle,tbExposure,lblExposureVal,4,28,half);
            PlaceSlider(lblBrightnessTitle,tbBrightness,lblBrightnessVal,12+half,28,half);
            PlaceSlider(lblContrastTitle,tbContrast,lblContrastVal,4,68,half);
            PlaceSlider(lblSaturationTitle,tbSaturation,lblSaturationVal,12+half,68,half);
            btnResetF.SetBounds(4,108,w,24);
        }

        private void LayoutDockControls()
        {
            if (lblAudioStatus == null) return;
            int w = Math.Max(180,ctrlContent.ClientSize.Width-8);
            int half = (w-4)/2, third = (w-8)/3;
            btnRes1080p.SetBounds(4,0,half,23);
            btnRes720p.SetBounds(8+half,0,half,23);
            btnCamUltraWide.Visible = btnCamMain.Visible = btnCamSelfie.Visible = false;
            if(cameraPicker!=null) cameraPicker.SetBounds(4,26,w,23);
            PlaceSlider(lblZoom,tbZoom,lblZoomVal,4,52,w);
            btnTorch.SetBounds(4,91,half,23);
            btnUsb.Text = "USB (ADB)";
            btnUsb.SetBounds(8+half,91,half,23);
            btnTogglePcAudio.SetBounds(4,117,half,23);
            btnToggleMic.SetBounds(8+half,117,half,23);
            btnTogglePcAudio.Text = isPcAudioStreaming ? "PC Audio: ON" : "PC Audio: OFF";
            btnToggleMic.Text = isMicStreaming ? "Mic: ON" : "Mic: OFF";
            bool webMain=mainDeviceId!=null && mainDeviceId.StartsWith("web:");
            btnTogglePcAudio.Enabled=btnToggleMic.Enabled=!webMain;
            btnUsb.Enabled=controlledDeviceId==null || !controlledDeviceId.StartsWith("web:");
            if(webMain) {btnTogglePcAudio.Text="PC Audio: Android";btnToggleMic.Text="Mic: Android";}
            lblAudioStatus.AutoSize = false;
            lblAudioStatus.AutoEllipsis = true;
            lblAudioStatus.SetBounds(4,143,w,18);
            LayoutPhoneCards(w);
        }

        private void LayoutPropertiesContent()
        {
            if(propContentPanel==null)return;
            int preferred=propContentPanel.Tag is int?(int)propContentPanel.Tag:propContentPanel.ClientSize.Height;
            float scale=Math.Min(1,Math.Max(1,propContentPanel.ClientSize.Height-8)/(float)Math.Max(1,preferred-8));
            foreach(Control control in propContentPanel.Controls){
                var label=control as Label;if(label!=null){label.AutoSize=false;label.AutoEllipsis=true;}
                Rectangle original=control.Tag is Rectangle?(Rectangle)control.Tag:control.Bounds;control.Tag=original;
                control.SetBounds(14,(int)Math.Round(original.Top*scale),Math.Max(80,propContentPanel.ClientSize.Width-28),Math.Max(16,(int)Math.Round(original.Height*scale)));
            }
        }

        private void RefreshStudioStatus()
        {
            if (streamStatus == null) return;
            streamStatus.Visible=false;
        }
    }
}
