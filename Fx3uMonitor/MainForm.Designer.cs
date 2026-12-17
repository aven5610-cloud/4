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
        ClientSize = new Size(960, 830);
        MinimumSize = new Size(900, 760);
        Name = "MainForm";
        StartPosition = FormStartPosition.CenterScreen;
        Text = "三菱 PLC FX3U 機台監控系統";

        ResumeLayout(false);
    }
}