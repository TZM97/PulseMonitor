# 隐私说明

- 本程序不包含联网、遥测、账号登录或数据上传功能。
- 运行数据仅保存在本机：
  - `PulseData/session_*.csv`
  - `PulseData/session_*.txt`
  - `PulseData/latest_session.txt`
  - `PulseData/network_totals.txt`
  - `PulseData/theme.txt`
- 如果程序所在目录不可写，数据会写入当前用户的“文档/PulseData”。
- 会话摘要只记录数据文件名，不记录完整本地路径；`PulseData` 仍可能包含进程名和硬件信息，公开分享前请先确认。
- 源代码中不包含用户名、邮箱、手机号、IP 地址、MAC 地址、设备序列号或本机绝对路径。
- 代码中的 `VID_046D`、`VID_24AE` 等是 USB 外设厂商/产品识别码，仅用于判断连接类型和电量读取方式，不能识别具体设备或个人。
- 本地运行生成的 `PulseData`、编译输出和截图已由 `.gitignore` 排除，不应提交到公开仓库。
