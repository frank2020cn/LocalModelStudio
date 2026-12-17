using LocalModelStudio.Domain;
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;

namespace LocalModelStudio.Runtime
{
    internal sealed class LanRuleInfo { public string Name { get; set; } public int Port { get; set; } public string Program { get; set; } public bool IsListening { get; set; } }
    internal sealed class FirewallManager
    {
        public string LastInspectionError { get; private set; }
        public List<LanRuleInfo> FindLanRules()
        {
            LastInspectionError = null; var result = new List<LanRuleInfo>();
            try
            {
                using (var process = Process.Start(new ProcessStartInfo { FileName = Path.Combine(Environment.SystemDirectory, "netsh.exe"), Arguments = "advfirewall firewall show rule name=all verbose", UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true }))
                {
                    var output = process.StandardOutput.ReadToEnd(); process.WaitForExit(15000);
                    var ruleMatches = Regex.Matches(output, @"^(?:Rule Name|规则名称):\s*(?<name>[^\r\n]+)[\s\S]*?(?=^(?:Rule Name|规则名称):|\z)", RegexOptions.IgnoreCase | RegexOptions.Multiline);
                    foreach (Match ruleMatch in ruleMatches)
                    {
                        var block = ruleMatch.Value;
                        if (!Regex.IsMatch(block, @"(?:Enabled|已启用):\s*(?:Yes|是)", RegexOptions.IgnoreCase) || !Regex.IsMatch(block, @"(?:Direction|方向):\s*(?:In|入站|入)", RegexOptions.IgnoreCase) || !Regex.IsMatch(block, @"(?:Action|操作):\s*(?:Allow|允许)", RegexOptions.IgnoreCase) || block.IndexOf("LocalSubnet", StringComparison.OrdinalIgnoreCase) < 0 || !Regex.IsMatch(block, @"(?:Protocol|协议):\s*TCP", RegexOptions.IgnoreCase)) continue;
                        var name = ruleMatch.Groups["name"]; var portText = Regex.Match(block, @"(?:LocalPort|本地端口):[^0-9]*(\d+)", RegexOptions.IgnoreCase); var program = Regex.Match(block, @"(?:Program|程序):\s*(.+)", RegexOptions.IgnoreCase); int port;
                        if (!name.Success || !portText.Success || !int.TryParse(portText.Groups[1].Value, out port)) continue;
                        var programText = program.Success ? program.Groups[1].Value.Trim() : ""; if (programText.IndexOf("llama-server.exe", StringComparison.OrdinalIgnoreCase) < 0 && !Regex.IsMatch(name.Value, "Qwen|LocalModel", RegexOptions.IgnoreCase)) continue;
                        result.Add(new LanRuleInfo { Name = name.Value.Trim(), Port = port, Program = programText, IsListening = IsLanListening(port) });
                    }
                    if (result.Count == 0 && (output.IndexOf("llama-server.exe", StringComparison.OrdinalIgnoreCase) >= 0 || output.IndexOf("LocalSubnet", StringComparison.OrdinalIgnoreCase) >= 0)) LastInspectionError = "发现相关防火墙配置，但没有规则同时满足启用、入站、允许、TCP、LocalSubnet、llama-server.exe 和数字端口条件。";
                }
            }
            catch (Exception ex) { LastInspectionError = ex.Message; }
            return result;
        }

        private static bool IsLanListening(int port)
        {
            try { return IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(x => x.Port == port && !IPAddress.IsLoopback(x.Address)); } catch { return false; }
        }
        public bool IsValid(DeploymentProfile profile)
        {
            return FindMatchingRule(profile) != null;
        }

        public LanRuleInfo FindMatchingRule(DeploymentProfile profile)
        {
            if (profile == null || string.IsNullOrWhiteSpace(profile.ServerExecutable)) return null;
            string expected; try { expected = Path.GetFullPath(profile.ServerExecutable); } catch { return null; }
            foreach (var rule in FindLanRules())
            {
                if (rule.Port != profile.Port || string.IsNullOrWhiteSpace(rule.Program)) continue;
                try { if (string.Equals(Path.GetFullPath(rule.Program.Trim('"')), expected, StringComparison.OrdinalIgnoreCase)) return rule; } catch { }
            }
            return null;
        }

        public async Task RepairAsync(DeploymentProfile profile)
        {
            var tools = Path.Combine(profile.InstanceDirectory, "tools"); Directory.CreateDirectory(tools);
            var script = Path.Combine(tools, "repair-firewall.ps1");
            var content = "$ErrorActionPreference='Stop'\r\n" +
                "$name='" + Ps(RuleName(profile)) + "'\r\n" +
                "$program='" + Ps(Path.GetFullPath(profile.ServerExecutable)) + "'\r\n" +
                "$route=Get-NetRoute -AddressFamily IPv4 -DestinationPrefix '0.0.0.0/0' | Sort-Object RouteMetric,InterfaceMetric | Select-Object -First 1\r\n" +
                "if(-not $route){throw 'No active IPv4 default route.'}\r\n" +
                "$alias=(Get-NetAdapter -InterfaceIndex $route.InterfaceIndex -ErrorAction Stop).Name\r\n" +
                "Get-NetFirewallRule -DisplayName $name -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction Stop\r\n" +
                "New-NetFirewallRule -DisplayName $name -Direction Inbound -Action Allow -Protocol TCP -LocalPort " + profile.Port +
                " -Program $program -RemoteAddress LocalSubnet -InterfaceAlias $alias -Profile Any -Description 'LocalModel Studio managed LocalSubnet rule.' | Out-Null\r\n";
            File.WriteAllText(script, content, new UTF8Encoding(true));
            var info = new ProcessStartInfo
            {
                FileName = "powershell.exe", Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\"",
                UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
            };
            using (var process = Process.Start(info))
            {
                await Task.Run(() => process.WaitForExit());
                if (process.ExitCode != 0) throw new InvalidOperationException("防火墙脚本执行失败，退出码 " + process.ExitCode + "。");
            }
            if (!IsValid(profile)) throw new InvalidOperationException("防火墙规则创建后校验失败。");
        }

        public async Task ResetLanRulesAsync()
        {
            var tools = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LocalModelStudio", "tools");
            Directory.CreateDirectory(tools);
            var script = Path.Combine(tools, "reset-lan-firewall.ps1");
            var content = "$ErrorActionPreference='Stop'\r\n" +
                "$rules = Get-NetFirewallRule -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -like 'LocalModel Studio*' -or $_.DisplayName -like 'Qwen*' }\r\n" +
                "if ($rules) { $rules | Remove-NetFirewallRule -ErrorAction Stop }\r\n";
            File.WriteAllText(script, content, new UTF8Encoding(true));
            var info = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\"",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using (var process = Process.Start(info))
            {
                await Task.Run(() => process.WaitForExit());
                if (process.ExitCode != 0) throw new InvalidOperationException("重置局域网防火墙规则失败，退出码 " + process.ExitCode + "。");
            }
        }

        private static string RuleName(DeploymentProfile profile)
        {
            var identity = string.IsNullOrWhiteSpace(profile.DisplayName) ? profile.InstanceId : profile.DisplayName;
            identity = Regex.Replace(identity ?? "local-model", @"[\r\n\t]+", " ").Trim(); if (identity.Length > 64) identity = identity.Substring(0, 64).Trim();
            return "LocalModel Studio - " + identity + " - LAN " + profile.Port;
        }
        private static string Ps(string value) { return value.Replace("'", "''"); }
    }
}
