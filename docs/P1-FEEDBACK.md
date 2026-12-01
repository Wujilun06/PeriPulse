# P1 反馈复验 · v0.2.1

## Viper V3 Pro SE

本机枚举到 2.4G 接收器 `1532:00DF`。其 `MI_00` 鼠标集合的 Usage Page/Usage 为 `0001/0002`，Feature 报告长度为 91 字节。原版用需要通用读写权限的句柄访问。修复版在此型号已核对的集合上用零访问权限共享句柄发送原有电量查询，Windows 成功送达并读回匹配的响应。响应报头的事务号为 `0x1F`，电量命令为 `0x80`，状态 `0x04` 表示命令超时，原因仍待确认。[Windows 系统 HID 集合访问方式](https://learn.microsoft.com/en-us/windows-hardware/drivers/hid/top-level-collections-opened-by-windows-for-system-use) · [OpenRazer 报告状态](https://github.com/openrazer/openrazer/blob/master/driver/razercommon.h)

总览和鼠标分类现在显示“接收器已识别 · 暂未取得电量”，并在筛选时将连接未确认和离线分开。详情显示本次未取得读数。未获得可信的实时百分比。

后续本机复测中，该接收器对相同的电量查询返回成功状态 `0x02`，PeriPulse 通过 2.4G 读到 **88%**。充电状态查询也返回成功。此结果确认了本机接收器的实际读数，之前超时的具体触发条件待复现。

## 键盘和耳机分类

复验发现 Windows 实际上报 `BWV4 TKL`、`MCHOSE G87 5.0`、`Furina Endless Solo of Solitude` 和 `REDMI Buds 8 活力版`。这些名称未命中旧规则，因此只出现在总览。已补齐分类识别和回归样本。

## 托盘悬停

设备名称取消固定宽度限制，必要时换行。悬停卡片按内容测量客户区，并补偿窗口边框占用。三行设备和长名称场景加入 WinUI 自测。

## 构建验证

Release x64 打包成功。从完整 ZIP 复验，349 项核心、41 项原有 WinUI、12 项主面板及悬停自测全部通过。完整归档的 SHA256 为 `9c0fdce56d2ce4f9b34febb487c8a0db6df84a272e8882a7bbd377ceabf784e5`。
