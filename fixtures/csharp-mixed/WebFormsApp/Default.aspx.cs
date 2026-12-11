using System;
using Lib;

namespace WebFormsApp
{
    public partial class _Default : System.Web.UI.Page
    {
        private readonly Calculator _calc = new Calculator();

        protected void Page_Load(object sender, EventArgs e) { }

        protected void SubmitButton_Click(object sender, EventArgs e)
        {
            ResultLabel.Text = _calc.Add(1, 2).ToString();
        }
    }
}
