# 保留 StudioTransformOrientation 原版的原因

调查 Kokyu 面板问题期间，曾发现 StudioTransformOrientation 1.1.2 的托管调用图没有对 `Main()` 的调用。该方法负责 Harmony 补丁和两个事件订阅，因此产生了“初始化未执行”的假设。

准确原件的真实 Studio 检查推翻了这个假设：30 个目标 postfix 已注册，场景载入和配置变更订阅各有一份，75 项只读检查全部通过。随后在空工作区创建四个临时文件夹，验证已有与新增对象的方向、内存对象加载、父子挂接和配置事件，共110项通过，临时对象已清理，静态状态和配置字节恢复。

Unity 历史 `MonoBehaviour.Main` 消息可由引擎原生分派；托管方法内部没有调用者，不代表引擎不会执行。[Unity 社区的历史讨论](https://discussions.unity.com/t/monobehaviour-main/673062)与本机观测相符，但社区讨论不是跨版本的正式 API 保证。

没有生成或部署 Orientation 候选。拟新增 `Start()` 的草稿被撤回，因为额外调用会有重复注册风险。最初只模拟 `Awake`／`Start` 的测试调度器漏掉了 `Main`，该合成失败不能作为原插件缺陷证据。

本记录用于避免重复误修，不宣称真实人物、所有对象类型、场景文件往返或长期性能都已通过。Kokyu 的两个 getter 修复有独立证据，不依赖这一被推翻的初始化假设。
