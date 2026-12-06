namespace NavalSuite
{
    /// <summary>
    /// 一个功能模块。Core 通过反射自动发现所有实现（Core 不硬引用任何模块），
    /// 按 Order 升序初始化。加新模块只需在 Modules\ 下放一个实现类。
    /// </summary>
    public interface ISuiteModule
    {
        /// <summary>模块名（日志/面板显示用）。</summary>
        string Name { get; }

        /// <summary>初始化顺序，小的先跑。</summary>
        int Order { get; }

        /// <summary>补丁与表默认值都在这里完成。允许抛异常：Core 会记录并继续下一个模块。</summary>
        void Initialize();

        /// <summary>F5 热重载时调用：重新读表并让内存里的状态跟上。</summary>
        void OnReload();
    }
}
