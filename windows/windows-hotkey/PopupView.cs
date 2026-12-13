using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DraftPreviewApp {
    internal static class Ink {
        internal static readonly Color Paper = Color.FromArgb(252,253,250);
        internal static readonly Color Forest = Color.FromArgb(19,54,46);
        internal static readonly Color Green = Color.FromArgb(20,100,75);
        internal static readonly Color Word = Color.FromArgb(24,47,40);
        internal static readonly Color Soft = Color.FromArgb(82,103,94);
        internal static readonly Color Line = Color.FromArgb(218,227,220);
        internal static readonly Color Mint = Color.FromArgb(222,243,231);
        internal static readonly Color Rust = Color.FromArgb(151,63,39);
        internal static GraphicsPath Round(RectangleF r,float radius) {
            float d=radius*2;
            var path=new GraphicsPath();
            path.AddArc(r.X,r.Y,d,d,180,90);
            path.AddArc(r.Right-d,r.Y,d,d,270,90);
            path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);
            path.AddArc(r.X,r.Bottom-d,d,d,90,90);
            path.CloseFigure();
            return path;
        }
        internal static void Shape(Graphics graphics,RectangleF r,float radius,Color fill,Color line) {
            using(var path=Round(r,radius))
            using(var brush=new SolidBrush(fill))
            using(var pen=new Pen(line)) {
                graphics.FillPath(brush,path);
                graphics.DrawPath(pen,path);
            }
        }
    }

    internal sealed class ActionKey : Button {
        private bool hover, down, chosen;
        internal bool Primary, Light, Flat;
        internal float ScaleFactor=1;
        internal bool Chosen {
            get {return chosen;}
            set {if(chosen!=value){chosen=value;Invalidate();}}
        }
        internal ActionKey() {
            DoubleBuffered=true;
            FlatStyle=FlatStyle.Flat;
            FlatAppearance.BorderSize=0;
            Cursor=Cursors.Hand;
            UseVisualStyleBackColor=false;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
        }
        protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){hover=false;down=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnMouseDown(MouseEventArgs e){down=true;Invalidate();base.OnMouseDown(e);}
        protected override void OnMouseUp(MouseEventArgs e){down=false;Invalidate();base.OnMouseUp(e);}
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            var fill=Flat?Ink.Paper:Color.White;
            var color=Flat?Ink.Green:Ink.Word;
            var outline=Flat?Ink.Paper:Ink.Line;
            if(hover){fill=Color.FromArgb(239,246,240);outline=Color.FromArgb(164,192,174);}
            if(chosen){fill=Ink.Mint;outline=Color.FromArgb(139,195,163);color=Color.FromArgb(13,88,63);}
            if(Primary){fill=hover?Ink.Forest:Ink.Green;color=Color.White;outline=fill;}
            if(Light){fill=hover?Color.FromArgb(53,88,76):Ink.Forest;color=Color.White;outline=fill;}
            if(!Enabled){fill=Color.FromArgb(232,237,232);outline=fill;color=Color.FromArgb(105,123,111);}
            if(down && Enabled){fill=Primary?Color.FromArgb(10,69,50):Color.FromArgb(203,227,214);}
            if(Focused && ShowFocusCues)outline=Primary?Ink.Forest:Ink.Green;
            g.Clear(Light?Ink.Forest:Ink.Paper);
            Ink.Shape(g,new RectangleF(1,1,Width-3,Height-3),7*ScaleFactor,fill,outline);
            TextRenderer.DrawText(g,Text,Font,new Rectangle(1,0,Width-2,Height-1),color,
                TextFormatFlags.NoPrefix|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
        }
    }

    internal sealed class PopupView : Form {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int size);

        private readonly float scale;
        private readonly Font heading,normal,small,strong,brand,large,closeFont;
        private bool resourcesDisposed;
        private readonly ActionKey[] options=new ActionKey[6];
        private readonly ActionKey action,again,close,restore;
        private readonly TextBox body;
        private readonly ContextMenuStrip more;
        private string original="", mode="auto", headingText="正在读取草稿", detail="将核对当前聊天和原稿。";
        private string status="读取中", hint="正在准备", count="";
        private bool error, busy, canWrite, inputLocked=true;
        private int tick;
        internal bool InCapture=true;
        internal event Action<string> MethodPicked;
        internal event Action Accepted, Cancelled, Regenerate, Restore;
        internal ActionKey PrimaryAction {get{return action;}}
        internal string PreviewText {get{return body.Text;}}
        internal string ActiveMethod {get{return mode;}}
        internal bool HasPreview {get{return canWrite;}}
        private int S(int unit){return (int)Math.Round(unit*scale);}
        private Rectangle Box(int x,int y,int width,int height){return new Rectangle(S(x),S(y),S(width),S(height));}
        private Font Face(float px,bool bold) {
            return new Font("Microsoft YaHei UI",px*scale,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
        }

        internal PopupView(Rectangle area,float dpi) {
            scale=Math.Min(dpi/96f,Math.Min((area.Width-14)/548f,(area.Height-24)/446f));
            scale=Math.Max(.72f,scale);
            AutoScaleMode=AutoScaleMode.None;
            DoubleBuffered=true;
            StartPosition=FormStartPosition.Manual;
            FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=false;
            MaximizeBox=false;
            MinimizeBox=false;
            BackColor=Ink.Paper;
            Text="Draft Preview · 草稿改写";
            ClientSize=new Size(S(548),S(446));
            Location=new Point(area.Left+(area.Width-Width)/2, area.Top+Math.Max(4,(area.Height-Height)/2));
            heading=Face(18,true);
            normal=Face(14,false);
            small=Face(12,false);
            strong=Face(13,true);
            large=Face(15,true);
            brand=new Font("Segoe UI",11.5f*scale,FontStyle.Bold,GraphicsUnit.Pixel);
            close=ButtonAt("×",496,13,36,35,()=>Raise(Cancelled));
            close.Light=true;
            closeFont=new Font("Segoe UI",23*scale,FontStyle.Regular,GraphicsUnit.Pixel);
            close.Font=closeFont;
            close.AccessibleName="关闭弹窗 Esc";
            var labels=new [] {"智能改写","更精简","补齐细节","拆成步骤","查漏补缺","更多  ▾"};
            int[] starts={18,119,196,283,370,457};
            int[] widths={96,72,82,82,82,74};
            for (int i=0;i<labels.Length;i++) {
                int slot=i;
                options[i]=ButtonAt(labels[i],starts[i],78,widths[i],35,()=>PickSlot(slot));
                options[i].Name="slot"+i;
            }
            more=new ContextMenuStrip { Font=normal,ShowImageMargin=false };
            foreach(var group in Directions.All.Where(d=>!Directions.Favorites.Contains(d.Id)).GroupBy(d=>d.Group)){
                var menu=new ToolStripMenuItem(group.Key);
                foreach(var item in group) {
                    var option=new ToolStripMenuItem(item.Label){ToolTipText=item.Description};
                    var selected=item;
                    option.Click+=(s,e)=>Pick(selected.Id);
                    menu.DropDownItems.Add(option);
                }
                more.Items.Add(menu);
            }
            body=new TextBox {
                Bounds=Box(32,186,486,165),BackColor=Color.White,ForeColor=Ink.Word,ReadOnly=true,
                Font=normal,Multiline=true,BorderStyle=BorderStyle.None,
                ShortcutsEnabled=true,ScrollBars=ScrollBars.Vertical,TabStop=true,WordWrap=true,
                AccessibleName="改写预览",Visible=false
            };
            Controls.Add(body);
            action=ButtonAt("回填原框  ↵",394,389,136,40,()=>Raise(Accepted));
            action.Primary=true;
            again=ButtonAt("重新改写",299,389,88,40,()=>Raise(Regenerate));
            again.Flat=true;again.Name="again";
            restore=ButtonAt("恢复原稿",205,389,89,40,()=>Raise(Restore));
            restore.Flat=true;
            restore.Visible=false;
            SetBusy("正在读取草稿","请稍候，完成后可选择改写方向。","读取中");
            SetSelected("auto");
        }
        internal void Prepare() {
            var window=Handle;
            foreach(Control control in Controls) {
                var handle=control.Handle;
            }
            using(var image=new Bitmap(Width,Height))DrawToBitmap(image,new Rectangle(Point.Empty,Size));
        }
        internal void EnableRestore(bool enabled){restore.Visible=enabled;}
        internal void Tick(int seconds) {
            if (!busy) return;
            tick=(tick+1)%32;
            hint=seconds>0 ? "已等待 "+seconds+" 秒   ·   Esc 关闭" : "Esc 关闭";
            if(seconds>=8 && status=="Codex") {
                headingText=seconds<20?"正在生成预览":"仍在等待模型响应";
                detail=seconds<20?"可以切换改写方向，原稿会保留。":"网络或模型响应较慢。可以按 Esc 取消，原稿不会改动。";
                Invalidate(Box(32,245,484,110));
            }
            Invalidate(Box(14,376,190,62));
            Invalidate(Box(35,212,478,37));
        }
        private ActionKey ButtonAt(string text,int x,int y,int w,int h,Action click) {
            var button=new ActionKey{Bounds=Box(x,y,w,h),Text=text,ScaleFactor=scale,Font=strong,BackColor=Ink.Paper};
            button.Click+=(s,e)=>click();
            Controls.Add(button);
            return button;
        }
        private static void Raise(Action callback){if(callback!=null)callback();}
        private void PickSlot(int slot) {
            if(slot==5) more.Show(options[slot],new Point(0,options[slot].Height));
            else Pick(Directions.Favorites[slot]);
        }
        private void Pick(string id) {
            if(inputLocked)return;
            SetSelected(id);
            if(MethodPicked!=null)MethodPicked(id);
        }
        private string referenceLine="";
        internal void SetReferences(string[] labels) {
            referenceLine=labels==null || labels.Length==0?"":"参考 · "+String.Join("、",labels);
        }
        internal void SetSelected(string id) {
            mode=id;
            for(int i=0;i<5;i++)options[i].Chosen=Directions.Favorites[i]==id;
            options[5].Chosen=!Directions.Favorites.Contains(id);
            Invalidate();
        }
        internal void SetOriginal(string text) {
            original=text.Replace("\r"," ").Replace("\n"," ").Trim();
            Invalidate();
        }
        internal void SetControls(bool allowPick,bool allowApply,bool allowRetry) {
            inputLocked=!allowPick;
            foreach(var button in options)button.Enabled=allowPick;
            canWrite=allowApply;
            action.Enabled=allowApply;
            again.Enabled=allowRetry;
            again.Visible=allowRetry;
            restore.Enabled=allowPick;
        }
        internal void SetBusy(string title,string subtitle,string badge) {
            busy=true; error=false; status=badge; headingText=title;detail=subtitle;
            hint="Esc 关闭";count="";
            body.Visible=false;
            action.Text="请稍候";
            SetControls(!InCapture,false,false);
            Invalidate();
        }
        internal void ShowPreview(string value,bool undo) {
            busy=false;error=false;status="待确认";
            count=value.Length+" 字";
            var size=TextRenderer.MeasureText(value,normal,new Size(S(470),Int32.MaxValue),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);
            body.ScrollBars=size.Height>S(150)?ScrollBars.Vertical:ScrollBars.None;
            body.Text=value.Replace("\r\n","\n").Replace("\n","\r\n");
            body.SelectionStart=0;
            body.SelectionLength=0;
            body.ScrollToCaret();
            body.Visible=true;
            body.BringToFront();
            hint="Enter 回填   ·   Esc 关闭";
            action.Text=undo?"恢复原稿  ↵":"回填原框  ↵";
            again.Text="重新改写";
            SetControls(true,true,true);
            Invalidate();
        }
        internal void SetError(string message,bool retryAllowed,bool chatUnavailable=false) {
            busy=false;error=true;count="";body.Visible=false;
            status="请检查";headingText=chatUnavailable?"暂时无法核对当前聊天":retryAllowed?"暂时无法改写":"请检查当前输入框";
            detail=message;hint="Esc 关闭";
            again.Text="重试";
            action.Text="等待预览";
            SetControls(retryAllowed,false,retryAllowed);
            Invalidate();
        }
        internal void RetryApply(string text,bool restoreOriginal) {
            ShowPreview(text,restoreOriginal);
            status="未写入";
            hint="预览已保留 · Esc 关闭";
            action.Text=restoreOriginal?"重试恢复  ↵":"重试回填  ↵";
            Invalidate();
        }
        internal void EnableRecheck() {
            again.Text="重新核对";
            action.Text="原稿已保留";
            SetControls(false,false,true);
        }
        internal void WritePending() {
            busy=false;
            SetControls(false,false,false);
            hint="正在核对原稿…";
            status="回填中";
            action.Text="正在回填";
            Invalidate();
        }

        protected override bool ShowWithoutActivation { get{return InCapture;} }
        protected override CreateParams CreateParams {
            get {
                var p=base.CreateParams;
                p.ExStyle|=0x80;
                p.ClassStyle|=0x20000;
                return p;
            }
        }
        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            int style=2;
            try {DwmSetWindowAttribute(Handle,33,ref style,4);}catch(EntryPointNotFoundException){}
        }
        protected override void WndProc(ref Message m) {
            if(m.Msg==0x21 && InCapture){m.Result=new IntPtr(3);return;}
            if(m.Msg==0x100 && (int)m.WParam==13){
                if(canWrite && !InCapture)Raise(Accepted);
                return;
            }
            base.WndProc(ref m);
        }
        protected override bool ProcessCmdKey(ref Message m,Keys key) {
            if(key==Keys.Escape){Raise(Cancelled);return true;}
            if(key==Keys.Enter || key==(Keys.Control|Keys.Enter)){
                if(canWrite && !InCapture)Raise(Accepted);
                return true;
            }
            if(key==(Keys.Control|Keys.G))return true;
            if(!inputLocked && (int)key>=(int)Keys.D1 && (int)key<=(int)Keys.D5){PickSlot((int)key-(int)Keys.D1);return true;}
            return base.ProcessCmdKey(ref m,key);
        }
        protected override void OnKeyDown(KeyEventArgs e) {
            if(e.KeyCode==Keys.Enter) {
                e.SuppressKeyPress=true;
                if(canWrite && !InCapture)Raise(Accepted);
                return;
            }
            base.OnKeyDown(e);
        }
        private void DrawStringLine(Graphics g, string text, Font face,Color color,Rectangle bounds,bool centered=false) {
            var flags=TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|
                TextFormatFlags.NoPadding|TextFormatFlags.EndEllipsis;
            if(centered)flags|=TextFormatFlags.HorizontalCenter;
            TextRenderer.DrawText(g,text,face,bounds,color,flags);
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.Clear(Ink.Paper);
            using(var accent=new SolidBrush(Ink.Forest))g.FillRectangle(accent,Box(0,0,548,62));
            using(var line=new Pen(Ink.Line))g.DrawRectangle(line,0,S(62),Width-1,Height-S(62)-1);
            Ink.Shape(g,Box(19,14,34,34),9*scale,Color.FromArgb(201,240,211),Color.FromArgb(201,240,211));
            using(var pen=new Pen(Ink.Forest,2.3f*scale)){
                pen.StartCap=System.Drawing.Drawing2D.LineCap.Round;pen.EndCap=System.Drawing.Drawing2D.LineCap.Round;
                g.DrawLine(pen,S(29),S(38),S(42),S(25));
                g.DrawLine(pen,S(29),S(32),S(36),S(25));
                g.DrawLine(pen,S(35),S(38),S(42),S(31));
            }
            DrawStringLine(g,"草稿改写",heading,Color.White,Box(65,12,100,36));
            DrawStringLine(g,"DRAFT",brand,Color.FromArgb(165,206,184),Box(158,16,95,31));
            DrawStringLine(g,status,small,Color.FromArgb(204,232,213),Box(408,15,82,32),true);
            DrawStringLine(g,"原稿",small,Ink.Soft,Box(21,120,34,23));
            DrawStringLine(g,String.IsNullOrEmpty(original)?"正在识别当前输入框…":original,small,Ink.Soft,Box(59,120,466,23));
            Ink.Shape(g,Box(19,150,510,218),9*scale,Color.White,Ink.Line);
            string caption=Directions.Find(mode).Label;
            if(body.Visible && !String.IsNullOrEmpty(referenceLine)) {
                int left=Math.Min(228,43+(int)Math.Ceiling(g.MeasureString(caption,strong).Width/scale));
                DrawStringLine(g,caption,strong,Ink.Green,Box(33,154,left-36,29));
                DrawStringLine(g,referenceLine,small,Ink.Soft,Box(left,155,456-left,27));
            } else DrawStringLine(g,caption,strong,Ink.Green,Box(33,154,410,29));
            DrawStringLine(g,count,small,Ink.Soft,Box(464,155,51,27),true);
            if(!body.Visible) {
                int cx=S(274);
                if(busy) {
                    using(var line=new Pen(Color.FromArgb(222,234,227),3*scale))g.DrawLine(line,cx-S(77),S(231),cx+S(77),S(231));
                    int shift=S((int)(53*Math.Sin(tick*Math.PI/16)));
                    using(var line=new Pen(Ink.Green,3*scale))g.DrawLine(line,cx-S(23)+shift,S(231),cx+S(23)+shift,S(231));
                }
                DrawStringLine(g,headingText,large,error?Ink.Rust:Ink.Word,Box(32,245,484,30),true);
                TextRenderer.DrawText(g,detail,small,Box(42,282,464,64),Ink.Soft,
                    TextFormatFlags.WordBreak|TextFormatFlags.HorizontalCenter|TextFormatFlags.NoPrefix);
            }
            DrawStringLine(g,hint,small,Ink.Soft,Box(20,390,183,38));
        }

        protected override void Dispose(bool disposing) {
            if (resourcesDisposed) return;
            base.Dispose(disposing);
            if (disposing) {
                resourcesDisposed=true;
                more.Dispose();
                foreach (var font in new[]{heading,normal,small,strong,large,brand,closeFont}) font.Dispose();
            }
        }
    }
}
