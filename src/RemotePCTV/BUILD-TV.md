# RemotePC TV 1.1.0 · 2026-12-27

这是一份独立的非官方电视客户端，基于 [Moonlight Android 12.2](https://github.com/moonlight-stream/moonlight-android/releases/tag/v12.2) 的 nonRoot 版。遵循 GNU GPL 第 3 版，见 LICENSE.txt。原作者保留相应版权。本版本按原样提供，不附带担保。请连同源码和许可证分发。

## 1.1.0 多电脑首页

主页在前台使用 Moonlight 自带的 ComputerManagerService。TvHostMonitor 负责生命周期与主机快照，TvHostList 根据 UUID 复用条目并保留焦点。仅在本地另存上次选择的 UUID，主机数据和证书继续保存在原有数据库中。直接进入应用列表时传入选定 UUID。冷启动需要 GL 探测或配对时，经未导出的 PcView 复用标准逻辑。PcView.java 内增加了 TvHostRequest.Pending 单次请求处理，仅匹配从首页选择的 UUID，切页或手动进入管理时取消。首页「管理」保留完整的主机操作。各主机共享同一套串流画质偏好。

## 修改内容

- 新的包名 io.remotepc.livingroom，保留 com.limelight 命名空间以兼容 JNI。图标、横幅、入口、清单和 Gradle 配置已更改。电视首页使用中文。串流核心沿用原版的协议、证书配对、连接、音视频和手柄转发。
- app/src/main/java/com/limelight/tv 目录包含可用遥控器操作的首页、四档预设、显示与解码能力查询、本地手柄检测。Game.java 的性能浮层多显示一行运行中的 Android 显示模式。显示模式和解码器性能点都只代表系统报告值，不能保证游戏实际输出或显示的独立帧数。
- app/src/test 为 Robolectric 测试。Make-Art.ps1 是可选的 Windows 图标生成脚本。应用不含开发电脑的 IP、配对信息和签名私钥。
- 原始源码归档来自 https://codeload.github.com/moonlight-stream/moonlight-android/zip/refs/tags/v12.2 ，SHA-256 为 deecec113ec149f13c823022f89807b18495f30b141851d66fe8d3dc9a348d4f 。

## 编译完整源码包

解压 RemotePC-TV-1.1.0-source.zip 到较短路径。使用 JDK 17 和 Android SDK，其中包含 Platform 37.0、Build Tools 36.0.0 / 37.0.0、Platform Tools，设置 ANDROID_HOME 和 JAVA_HOME。在含 gradlew.bat 的目录运行下列命令。首次编译需要访问 Maven Central、Google Maven 和 JitPack。也可用本地 Gradle 9.7.1 代替 Gradle Wrapper。

    .\gradlew.bat :app:assembleNonRootRelease :app:testNonRootDebugUnitTest

未签名 APK 位于 app/build/outputs/apk/nonRoot/release。分发前请用自己的 Android 签名密钥通过 apksigner 签名并验证。不同签名不能直接覆盖既有安装。调试版包名另带 .debug 后缀。

## 原生库

app/src/main/jniLibs 中的四个 libmoonlight-core.so 原样来自 [官方非 Root APK](https://github.com/moonlight-stream/moonlight-android/releases/download/v12.2/app-nonRoot-release.apk)，该 APK 的 SHA-256 为 a871f6190365386ef3ac5722a016d4da015ee1555631ec257f6e5dc3f4a45fe0 。常规构建复用这些库，不需要 NDK。

目录 app/src/main/jni 包含上游 Android.mk、Application.mk、JNI 桥接及 moonlight-common-c、enet、nanors 源码。native-sources.txt 记录各子模块的提交和校验值。若要从 C 源码替换原生库，可在工程根目录用 NDK 29.0.14206865 按上游 nonRoot 选项构建，在 PowerShell 中运行以下命令，再重新编译 APK。

    & "$env:ANDROID_NDK_HOME\ndk-build.cmd" -C app/src/main NDK_PROJECT_PATH=. PRODUCT_FLAVOR=nonRoot 'APP_ABI=arm64-v8a armeabi-v7a x86 x86_64' NDK_LIBS_OUT=jniLibs

原版附带的 Opus 与 OpenSSL 静态依赖、头文件位于 jni/moonlight-core/opus 和 openssl，构建资料见 [moonlight-mobile-deps](https://github.com/cgutman/moonlight-mobile-deps)、[Opus](https://opus-codec.org/)、[OpenSSL](https://github.com/openssl/openssl/tree/openssl-4.0.2)。其余依赖及精确版本见 app/build.gradle，各第三方组件保留自己的许可证。

## 从 RemotePC 工作区准备源码

如果使用的是 RemotePC 仓库内的增量文件，而非已经展开的完整源码包，在仓库根目录使用 PowerShell 7 运行以下命令。Prepare.ps1 在新目录内校验并展开上游源码、原生依赖和覆盖文件，已展开的源码包可以跳过此步。

    .\src\RemotePCTV\Prepare.ps1 -Destination .\.tools\android\tv-new
