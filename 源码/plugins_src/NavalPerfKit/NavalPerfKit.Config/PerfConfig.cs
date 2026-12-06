using BepInEx.Configuration;

namespace NavalPerfKit.Config;

public static class PerfConfig
{
	public static ConfigEntry<bool> EnableBoidCollisionBatch;

	public static ConfigEntry<int> MinCommandsPerJob;

	public static ConfigEntry<bool> LogDiagnostics;

	public static void Bind(ConfigFile cfg)
	{
		EnableBoidCollisionBatch = cfg.Bind<bool>("BoidCollision", "EnableBatch", true, "启用 Boid 避障球扫批处理。关闭时回退到原版逐帧同步 SphereCast。");
		MinCommandsPerJob = cfg.Bind<int>("BoidCollision", "MinCommandsPerJob", 8, "每个 Job 最少处理的命令数。太小调度开销高，太大并行度不足。8~16 合适。");
		LogDiagnostics = cfg.Bind<bool>("Diagnostics", "Log", true, "每秒输出一次批处理统计（命令数 / 用时）。仅调试用。");
	}
}
