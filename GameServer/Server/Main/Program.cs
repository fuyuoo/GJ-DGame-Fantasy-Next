// ================================================================================
// Fantasy-Next 服务器入口
// ================================================================================
// 每个引用了框架的程序集都要调用一次自己的初始化类（类名 = 程序名的 - 和 . 换成 _，再加 _AssemblyInitializer），
// 把协议、消息处理器、实体系统注册给框架，必须在 Host.Run 之前完成。

using System.Runtime.InteropServices;
using Fantasy.Generated;

await new Entity_AssemblyInitializer().Initialize();
await new Hotfix_AssemblyInitializer().Initialize();
await new Main_AssemblyInitializer().Initialize();

// systemctl stop、kill 发 SIGTERM：转成取消，让 Host 走完整的关闭流程（与 Ctrl+C 相同），见 fantasy command-line.md 第 5 节。
using var shutdown = new CancellationTokenSource();
using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
{
    context.Cancel = true;
    shutdown.Cancel();
});
Fantasy.Host.Run(args, shutdown);
