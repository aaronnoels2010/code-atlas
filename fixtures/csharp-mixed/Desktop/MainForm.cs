using System.Windows.Forms;

namespace Desktop;

public partial class MainForm : Form
{
    public MainForm() { InitializeComponent(); }
    private void OkButton_Click(object sender, System.EventArgs e) { Close(); }
}
