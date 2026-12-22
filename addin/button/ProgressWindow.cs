using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace Dutchman.Export.Sw
{
    /// <summary>
    /// A small window that says what the export is doing. It runs on a thread of its own, because SolidWorks' thread is
    /// busy with the export and would not draw it.
    /// </summary>
    public sealed class ProgressWindow : IDisposable
    {
        private readonly Thread _thread;
        private readonly ManualResetEvent _ready = new ManualResetEvent(false);
        private Form _form;
        private Label _label;

        public ProgressWindow(string title)
        {
            _thread = new Thread(delegate() { Run(title); }) { IsBackground = true };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            _ready.WaitOne();
        }

        private void Run(string title)
        {
            _form = new Form
            {
                Text = title, ClientSize = new Size(420, 80), FormBorderStyle = FormBorderStyle.FixedDialog, ControlBox = false, ShowInTaskbar = false,
                StartPosition = FormStartPosition.CenterScreen, TopMost = true
            };
            _label = new Label { Dock = DockStyle.Fill, Padding = new Padding(12, 12, 12, 0), AutoEllipsis = true, Text = "Starting" };
            _form.Controls.Add(_label);
            _form.Controls.Add(new ProgressBar { Dock = DockStyle.Bottom, Height = 18, Style = ProgressBarStyle.Marquee });
            _form.Shown += delegate { _ready.Set(); };
            try { Application.Run(_form); }
            finally { _ready.Set(); }
        }

        /// <summary>Show what is being done now. This does not wait for the window.</summary>
        public void Show(string step) { Post(delegate { _label.Text = step; }); }

        public void Dispose()
        {
            Post(delegate { _form.Close(); });
            _thread.Join(5000);
        }

        private void Post(MethodInvoker what)
        {
            try { _form.BeginInvoke(what); }
            catch (InvalidOperationException) { } // the window is gone, and the export goes on without it
        }
    }
}
