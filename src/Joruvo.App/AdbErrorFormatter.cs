using System.ComponentModel;
using Joruvo.Core.Adb;

namespace Joruvo.App;

/// <summary>Converts adb exceptions and device states into short, actionable UI messages.</summary>
public sealed record AdbErrorInfo(string Title, string Detail, bool AdbMissing = false, bool Unauthorized = false, bool Offline = false)
{
    public static AdbErrorInfo Describe(Exception exception)
    {
        var text = exception.Message ?? string.Empty;
        var result = (exception as AdbException)?.Result;
        var haystack = text + "\n" + (result?.CombinedOutput ?? string.Empty);
        var detail = DescribeDetail(exception, result);

        if (exception is Win32Exception ||
            result is { ExitCode: -1 } ||
            text.Contains("找不到 adb", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("adb not found", StringComparison.OrdinalIgnoreCase))
        {
            return new AdbErrorInfo(
                "未找到 adb",
                "点击“依赖…”自动下载 platform-tools（不会安装到系统），或在下方选择现有的 adb.exe。",
                AdbMissing: true);
        }

        if (haystack.Contains("not found", StringComparison.OrdinalIgnoreCase) ||
            haystack.Contains("no such device", StringComparison.OrdinalIgnoreCase))
        {
            return new AdbErrorInfo(
                "设备未找到",
                "设备可能已断开，或序列号已变化。请返回设备管理器重新连接。",
                Offline: true);
        }

        if (haystack.Contains("unauthorized", StringComparison.OrdinalIgnoreCase))
        {
            return new AdbErrorInfo(
                "设备未授权",
                "解锁手机，在“允许 USB 调试吗？”弹窗中勾选“始终允许”并点击允许。",
                Unauthorized: true);
        }

        if (haystack.Contains("no permissions", StringComparison.OrdinalIgnoreCase))
        {
            return new AdbErrorInfo(
                "没有 USB 访问权限",
                "请更换数据线/接口，安装手机驱动，或在手机上重新授权 USB 调试。",
                Unauthorized: true);
        }

        if (haystack.Contains("offline", StringComparison.OrdinalIgnoreCase))
        {
            return new AdbErrorInfo(
                "设备离线",
                "重新插拔数据线，或在手机上关闭再打开 USB 调试。",
                Offline: true);
        }

        if (haystack.Contains("failed to push", StringComparison.OrdinalIgnoreCase))
        {
            return new AdbErrorInfo(
                "无法启动投屏服务",
                "向手机推送 scrcpy-server 失败。请确认手机已解锁、USB 调试已授权，然后重试。" +
                (detail.Length > 0 ? "\n" + detail : string.Empty));
        }

        if (haystack.Contains("more than one", StringComparison.OrdinalIgnoreCase))
        {
            return new AdbErrorInfo(
                "检测到多台设备",
                "请在设备列表中选择要投屏的一台。");
        }

        if (haystack.Contains("cannot connect to daemon", StringComparison.OrdinalIgnoreCase) ||
            haystack.Contains("adb server", StringComparison.OrdinalIgnoreCase))
        {
            return new AdbErrorInfo(
                "adb 服务未就绪",
                "请确认 adb 版本与手机兼容，然后点击重试。应用不会结束其它正在使用的 adb 服务。");
        }

        if (exception is OperationCanceledException or TimeoutException)
        {
            return new AdbErrorInfo(
                "adb 响应超时",
                "请检查数据线、手机是否休眠，或点击重试。");
        }

        return new AdbErrorInfo(
            "adb 操作失败",
            detail);
    }

    public static AdbErrorInfo DescribeDevice(AdbDevice device)
    {
        return device.State switch
        {
            AdbDeviceState.Unauthorized => new AdbErrorInfo(
                "等待手机授权",
                "解锁手机，在 USB 调试授权弹窗中勾选“始终允许”并点击允许。",
                Unauthorized: true),
            AdbDeviceState.NoPermissions => new AdbErrorInfo(
                "没有 USB 访问权限",
                "请更换数据线/接口并重新授权 USB 调试。",
                Unauthorized: true),
            AdbDeviceState.Offline => new AdbErrorInfo(
                "设备离线",
                "重新插拔数据线，或在手机上关闭再打开 USB 调试。",
                Offline: true),
            _ => new AdbErrorInfo("设备状态未知", "请重新插拔设备或点击刷新。"),
        };
    }

    private static string DescribeDetail(Exception exception, AdbResult? result)
    {
        var output = result?.CombinedOutput.Trim();
        var message = exception.Message.Trim();

        if (!string.IsNullOrEmpty(output) &&
            !output.Contains(message, StringComparison.OrdinalIgnoreCase))
        {
            message = string.IsNullOrEmpty(message) ? output : $"{message}\n{output}";
        }

        if (message.Length <= 360)
        {
            return message;
        }

        return message[..357] + "…";
    }
}
