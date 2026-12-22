using System;

namespace WebFormsReportOnly
{
    public partial class Default : System.Web.UI.Page
    {
        protected void Page_Load(object sender, EventArgs e)
        {
            Message.Text = "This fixture is out of scope. Analyze must stop, not convert.";
        }
    }
}
