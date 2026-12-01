using System.Globalization;

namespace MyFirstMod
{
    /// <summary>
    /// 可编辑数值。MechJeb 里到处都是这个东西：GUI 只认字符串，但业务逻辑只认 double，
    /// Text 负责“正在输入中”的原始文本，Val 负责解析好的值。
    /// 这样做的好处：输入 "1." 或 "-" 这种中间态不会被立刻纠正成别的数字。
    /// </summary>
    public class EditableDouble
    {
        private string _text;
        private double _val;

        public EditableDouble(double value = 0)
        {
            _val = value;
        }

        public double Val
        {
            get => _val;
            set
            {
                if (_val.Equals(value)) return;
                _val  = value;
                _text = null; // 下次读 Text 时重新格式化
            }
        }

        public string Text
        {
            get => _text ?? (_text = _val.ToString("G", CultureInfo.CurrentCulture));
            set
            {
                if (value == _text) return;
                _text = value;
                if (double.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out double parsed))
                    _val = parsed;
            }
        }

        public static implicit operator double(EditableDouble d) => d.Val;
    }

    /// <summary>整数版，给“级数 / 采样数”这类参数用</summary>
    public class EditableInt
    {
        private string _text;
        private int    _val;

        public EditableInt(int value = 0)
        {
            _val = value;
        }

        public int Val
        {
            get => _val;
            set
            {
                if (_val == value) return;
                _val  = value;
                _text = null;
            }
        }

        public string Text
        {
            get => _text ?? (_text = _val.ToString(CultureInfo.CurrentCulture));
            set
            {
                if (value == _text) return;
                _text = value;
                if (int.TryParse(value, NumberStyles.Integer, CultureInfo.CurrentCulture, out int parsed))
                    _val = parsed;
            }
        }
    }
}
