using System;
using System.Globalization;
using System.Drawing;
using System.Windows.Forms;

// Decimal affine conversions cover unit conversions with an optional offset.
class Converter
{
    public static decimal ConvertValue(decimal value, decimal factor, decimal offset)
    {
        return checked(value * factor + offset);
    }

    public static void Open(Package p)
    {
        using (var f = UI.Window(p.name, 450, 266))
        {
            UI.Fixed(f);
            var label = UI.Label(p.description, 20, 12, 410, 42);
            var unit = UI.Label(p.from, 20, 72, 148, 32);
            var input = new TextBox
            {
                Left = 172,
                Top = 77,
                Width = 251,
                Text = "0"
            };
            var result = UI.Label("", 20, 142, 408, 84, 14);
            Action calc = () =>
            {
                decimal value;
                if (!decimal.TryParse(input.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out value))
                {
                    result.Text = "请输入有效数字";
                    return;
                }

                try
                {
                    result.Text = ConvertValue(value, p.factor, p.offset).ToString("G29") + " " + p.to;
                }
                catch (OverflowException)
                {
                    result.Text = "数值超出范围";
                }
            };
            input.TextChanged += (s, e) => calc();
            f.Controls.AddRange(new Control[] { label, unit, input, result });
            calc();
            f.ShowDialog();
        }
    }
}