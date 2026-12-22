using System;
using System.IO;
using System.Windows.Forms;

class Setup
{
    [STAThread]
    static void Main()
    {
        try
        {
            string exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "工具箱.exe");
            if (!File.Exists(exe))
                throw new Exception("请完整解压后再运行配置程序。");
            if (exe.StartsWith(@"\\") || new DriveInfo(Path.GetPathRoot(exe)).DriveType == DriveType.Network)
                throw new Exception("请使用本机磁盘。");
            dynamic p = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", true));
            foreach (int profile in new[]
            {
                1,
                2,
                4
            }

            )
                if (!p.FirewallEnabled[profile])
                    throw new Exception("请在 Windows 安全中心启用域、专用和公用网络的防火墙，再重新配置。");
            foreach (int profile in new[]
            {
                1,
                2,
                4
            }

            )
            {
                var excluded = p.ExcludedInterfaces[profile] as Array;
                if (excluded != null && excluded.Length > 0)
                    throw new Exception("防火墙配置排除了部分网络接口，请先检查系统策略。");
            }

            if ((int)p.LocalPolicyModifyState != 0)
                throw new Exception("当前系统策略限制本地防火墙规则，请联系管理员。");
            foreach (int d in new[]
            {
                1,
                2
            }

            )
            {
                string name = "Gongjuxiang.Offline." + d;
                dynamic rule = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule", true));
                rule.Name = name;
                rule.ApplicationName = exe;
                rule.Direction = d;
                rule.Action = 0;
                rule.Protocol = 256;
                rule.Profiles = int.MaxValue;
                rule.Enabled = true;
                rule.InterfaceTypes = "All";
                rule.Description = "工具箱：阻止所有网络连接";
                p.Rules.Add(rule);
            }

            MessageBox.Show("已设置工具箱的入站和出站阻止规则。现在可以双击「工具箱.exe」。", "工具箱 · 配置完成");
        }
        catch (Exception e)
        {
            MessageBox.Show(e.Message, "工具箱 · 配置失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            Environment.ExitCode = 1;
        }
    }
}