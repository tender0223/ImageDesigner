using System;
using System.Drawing;
using System.Windows.Forms;

namespace ImageDesigner
{
    /// <summary>新建空白画布（脚本作图的起始素材）。</summary>
    public class NewImageDialog : Form
    {
        private readonly NumericUpDown _numW, _numH;

        public int NewWidth { get { return (int)_numW.Value; } }
        public int NewHeight { get { return (int)_numH.Value; } }

        public NewImageDialog()
        {
            Text = "新建画布";
            ClientSize = new Size(300, 130);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            Font = new Font("微软雅黑", 9f);

            Label lb1 = new Label();
            lb1.Text = "宽度:";
            lb1.Location = new Point(30, 22);
            lb1.AutoSize = true;
            _numW = new NumericUpDown();
            _numW.Minimum = 1; _numW.Maximum = 20000; _numW.Value = 800;
            _numW.Location = new Point(80, 18);
            _numW.Width = 90;
            Label lb2 = new Label();
            lb2.Text = "高度:";
            lb2.Location = new Point(180, 22);
            lb2.AutoSize = true;
            _numH = new NumericUpDown();
            _numH.Minimum = 1; _numH.Maximum = 20000; _numH.Value = 600;
            _numH.Location = new Point(230, 18);
            _numH.Width = 90;
            // 重新排布：宽高各占一列
            _numH.Location = new Point(230, 18);

            Label hint = new Label();
            hint.Text = "画布初始为透明背景（PNG 可保留）";
            hint.Location = new Point(30, 52);
            hint.AutoSize = true;
            hint.ForeColor = Color.Gray;

            Button ok = new Button();
            ok.Text = "确定";
            ok.Size = new Size(90, 30);
            ok.Location = new Point(60, 82);
            ok.DialogResult = DialogResult.OK;
            Button cancel = new Button();
            cancel.Text = "取消";
            cancel.Size = new Size(90, 30);
            cancel.Location = new Point(160, 82);
            cancel.DialogResult = DialogResult.Cancel;

            Controls.Add(lb1); Controls.Add(_numW);
            Controls.Add(lb2); Controls.Add(_numH);
            Controls.Add(hint);
            Controls.Add(ok); Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;
        }
    }
}
