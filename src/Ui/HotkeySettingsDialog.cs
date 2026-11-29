using System;
using System.Drawing;
using System.Windows.Forms;

namespace ImageDesigner
{
    /// <summary>快捷键设置：总开关、逐项自定义（按键捕获）、恢复默认。</summary>
    public class HotkeySettingsDialog : Form
    {
        private CheckBox _chkEnabled;
        private ListView _list;
        private Button _btnEdit, _btnClear, _btnReset, _btnOk, _btnCancel;

        public HotkeySettingsDialog()
        {
            Text = "快捷键设置";
            ClientSize = new Size(560, 470);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            Font = new Font("微软雅黑", 9f);

            _chkEnabled = new CheckBox();
            _chkEnabled.Text = "启用功能快捷键（Ctrl+S/Ctrl+Z 等系统组合始终可用）";
            _chkEnabled.AutoSize = true;
            _chkEnabled.Location = new Point(14, 14);
            _chkEnabled.Checked = Shortcuts.Enabled;

            _list = new ListView();
            _list.View = View.Details;
            _list.FullRowSelect = true;
            _list.Columns.Add("功能", 250);
            _list.Columns.Add("快捷键", 200);
            _list.Location = new Point(14, 44);
            _list.Size = new Size(532, 330);
            _list.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

            Label tip = new Label();
            tip.Text = "选中一行后点『修改』，按下新按键即可捕获；Ctrl 组合保留给系统功能。";
            tip.AutoSize = true;
            tip.Location = new Point(14, 382);
            tip.ForeColor = Color.Gray;
            tip.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;

            _btnEdit = new Button();
            _btnEdit.Text = "修改选中";
            _btnEdit.Size = new Size(96, 30);
            _btnEdit.Location = new Point(90, 414);
            _btnEdit.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _btnEdit.Click += delegate { EditSelected(); };
            _btnClear = new Button();
            _btnClear.Text = "清除选中";
            _btnClear.Size = new Size(96, 30);
            _btnClear.Location = new Point(192, 414);
            _btnClear.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _btnClear.Click += delegate { SetSelected(Keys.None); };
            _btnReset = new Button();
            _btnReset.Text = "恢复默认";
            _btnReset.Size = new Size(96, 30);
            _btnReset.Location = new Point(294, 414);
            _btnReset.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _btnReset.Click += delegate { Shortcuts.Reset(); FillList(); };
            _btnOk = new Button();
            _btnOk.Text = "确定";
            _btnOk.Size = new Size(80, 30);
            _btnOk.Location = new Point(382, 414);
            _btnOk.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _btnOk.Click += delegate { Shortcuts.Enabled = _chkEnabled.Checked; Shortcuts.Save(); Close(); };
            _btnCancel = new Button();
            _btnCancel.Text = "取消";
            _btnCancel.Size = new Size(80, 30);
            _btnCancel.Location = new Point(466, 414);
            _btnCancel.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _btnCancel.Click += delegate { Shortcuts.Load(); Close(); };

            Controls.Add(_chkEnabled);
            Controls.Add(_list);
            Controls.Add(tip);
            Controls.Add(_btnEdit); Controls.Add(_btnClear); Controls.Add(_btnReset);
            Controls.Add(_btnOk); Controls.Add(_btnCancel);
            CancelButton = _btnCancel;

            FillList();
        }

        private void FillList()
        {
            _list.Items.Clear();
            foreach (HotkeyAction a in Shortcuts.AllActions())
            {
                ListViewItem it = new ListViewItem(Shortcuts.ActionName(a));
                it.SubItems.Add(Shortcuts.Display(a));
                it.Tag = a;
                _list.Items.Add(it);
            }
        }

        private HotkeyAction? SelectedAction()
        {
            if (_list.SelectedIndices.Count == 0) return null;
            return (HotkeyAction)_list.SelectedItems[0].Tag;
        }

        private void EditSelected()
        {
            HotkeyAction? a = SelectedAction();
            if (!a.HasValue) { MessageBox.Show(this, "请先选中要修改的功能。", "快捷键设置", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            using (KeyCaptureDialog cap = new KeyCaptureDialog())
            {
                if (cap.ShowDialog(this) != DialogResult.OK) return;
                SetSelected(cap.Captured);
            }
        }

        private void SetSelected(Keys keys)
        {
            HotkeyAction? a = SelectedAction();
            if (!a.HasValue) { MessageBox.Show(this, "请先选中一项功能。", "快捷键设置", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            string conflict = Shortcuts.Set(a.Value, keys);
            if (conflict != null)
            {
                DialogResult r = MessageBox.Show(this,
                    string.Format("按键 {0} 已被『{1}』使用，确定改用？冲突项将被清除。", Shortcuts.Display(a.Value), conflict),
                    "快捷键冲突", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (r != DialogResult.Yes)
                {
                    Shortcuts.Load(); // 回滚本次设置
                    FillList();
                    return;
                }
                // 清除冲突项
                foreach (HotkeyAction other in Shortcuts.AllActions())
                {
                    if (other != a.Value && Shortcuts.Get(other) == keys) Shortcuts.Set(other, Keys.None);
                }
            }
            FillList();
        }

        /// <summary>按键捕获小窗。</summary>
        private class KeyCaptureDialog : Form
        {
            public Keys Captured = Keys.None;
            private readonly Label _lbl;

            public KeyCaptureDialog()
            {
                Text = "按下新快捷键";
                ClientSize = new Size(300, 90);
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = false;
                MinimizeBox = false;
                StartPosition = FormStartPosition.CenterParent;
                ShowInTaskbar = false;
                KeyPreview = true;
                Font = new Font("微软雅黑", 9f);
                _lbl = new Label();
                _lbl.Text = "请按下新快捷键…（Esc 取消）";
                _lbl.AutoSize = true;
                _lbl.Location = new Point(30, 30);
                Controls.Add(_lbl);
                KeyDown += OnKeyDownHandler;
            }

            private void OnKeyDownHandler(object s, KeyEventArgs e)
            {
                e.Handled = true;
                if (e.KeyCode == Keys.Escape && e.Modifiers == Keys.None) { Close(); return; }
                if (e.KeyCode == Keys.ControlKey || e.KeyCode == Keys.ShiftKey || e.KeyCode == Keys.Menu
                    || e.KeyCode == Keys.LWin || e.KeyCode == Keys.RWin) return; // 纯修饰键忽略
                Captured = e.KeyData;
                _lbl.Text = "已捕获: " + new KeysConverter().ConvertToString(Captured);
                DialogResult = DialogResult.OK;
                Close();
            }
        }
    }
}
