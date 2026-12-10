#nullable enable

namespace Fx3uMonitor;

partial class MainForm
{
    private System.ComponentModel.IContainer? components = null;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            components?.Dispose();
            _plcClient.Dispose();
        }
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        SuspendLayout();

        AutoScaleDimensions = new SizeF(7F, 15F);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(920, 720);
        MinimumSize = new Size(880, 680);
        Name = "MainForm";
        StartPosition = FormStartPosition.CenterScreen;
        Text = "三菱 PLC FX3U 機台監控系統";

        ResumeLayout(false);
    }
}