using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

class ProfilePreview : Panel
{
    readonly MonoCombo section = new MonoCombo();
    readonly DataGridView table = new DataGridView();
    Snapshot snapshot;

    public ProfilePreview()
    {
        section.AccessibleName = "方案内容分类";
        section.DropDownStyle = ComboBoxStyle.DropDownList;
        section.Dock = DockStyle.Top;
        table.AccessibleName = "设置明细";
        table.Dock = DockStyle.Fill;
        table.ReadOnly = true;
        table.AllowUserToAddRows = table.AllowUserToDeleteRows = false;
        table.AllowUserToResizeRows = false;
        table.RowHeadersVisible = false;
        table.EnableHeadersVisualStyles = false;
        table.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        table.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
        table.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        table.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
        table.DefaultCellStyle.Padding = new Padding(5, 4, 5, 4);
        table.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        table.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        table.MultiSelect = false;
        Controls.Add(table);
        Controls.Add(section);
        section.SelectedIndexChanged += (sender, args) => Render();
    }

    public void Bind(Snapshot value)
    {
        snapshot = value;
        section.Items.Clear();
        section.Items.Add("方案概览");
        if (value != null && value.Power != null && value.Power.Options != null)
        {
            foreach (var group in value.Power.Options.GroupBy(o => o.Group))
                section.Items.Add(new GroupItem { Id = group.Key, Name = SingleLine(group.First().Category) });
        }
        section.Enabled = section.Items.Count > 1;
        section.SelectedIndex = 0;
    }

    class GroupItem
    {
        public Guid Id;
        public string Name;
        public override string ToString() { return "电源 · " + Name; }
    }

    // Embedded line breaks in a driver label should not move its values to another row.
    static string SingleLine(string value)
    {
        return string.Join(" ", (value ?? "").Replace('\0', ' ').Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
    }

    void Column(string title, float weight)
    {
        var column = new DataGridViewTextBoxColumn { HeaderText = title, FillWeight = weight, SortMode = DataGridViewColumnSortMode.NotSortable };
        table.Columns.Add(column);
    }

    void Render()
    {
        table.SuspendLayout();
        try
        {
            table.Rows.Clear();
            table.Columns.Clear();
            var group = section.SelectedItem as GroupItem;
            Column("设置项目", group == null ? 33 : 60);
            if (group == null)
            {
                Column("已保存的值", 67);
                if (snapshot == null) { table.Rows.Add("方案", "还没有方案，可先备份当前设置。"); return; }
                table.Rows.Add("方案名称", snapshot.Name);
                table.Rows.Add("保存时间", snapshot.SavedAt());
                foreach (var pair in snapshot.Overview())
                    table.Rows.Add(pair.Key, pair.Value);
            }
            else
            {
                Column("接电值", 20); Column("电池值", 20);
                table.Columns[1].ToolTipText = table.Columns[2].ToolTipText = "Windows 原始参数值或选项编号";
                foreach (var option in snapshot.Power.Options.Where(o => o.Group == group.Id))
                    table.Rows.Add(SingleLine(option.Label), option.AC.HasValue ? option.AC.ToString() : "—", option.DC.HasValue ? option.DC.ToString() : "—");
            }
        }
        finally
        {
            table.ClearSelection();
            table.ResumeLayout(true);
        }
    }

    public void ApplyColors()
    {
        table.BackgroundColor = table.DefaultCellStyle.BackColor = Theme.Surface;
        table.DefaultCellStyle.ForeColor = Theme.Text;
        table.DefaultCellStyle.SelectionBackColor = Theme.Primary;
        table.DefaultCellStyle.SelectionForeColor = Theme.OnPrimary;
        table.ColumnHeadersDefaultCellStyle.BackColor = Theme.Inset;
        table.ColumnHeadersDefaultCellStyle.ForeColor = Theme.Text;
        table.GridColor = Theme.Line;
    }
}


