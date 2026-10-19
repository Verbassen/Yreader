# FontID 本地 CPU 资源

官方模型：[issai/FontID](https://huggingface.co/issai/FontID/tree/bd6f54235e84e3b06a829158fa6fad829a74233d)。固定修订 `bd6f54235e84e3b06a829158fa6fad829a74233d`。官方模型卡声明 Apache-2.0；保留原始 README、类别表、配置和 Apache 2.0 许可全文。训练数据没有随软件分发，数据集许可不被描述为字体文件下载授权。

官方权重 model.safetensors 的 SHA-256 为 `A81DB31D69D9B7779EB40EDD83E79368BA5BA670DFF7D4FCD991F9598AD49625`。本目录的 ONNX 是开发时从上述权重转换的派生资源，并非上游直接发布的 ONNX；未训练或微调。

转换采用 PyTorch 2.8.0 CPU、Transformers 4.55.2、ONNX opset 17。保留字体、语言、样式三个输出，移除未使用的颜色输出。为避免把某个固定宽高比例错误地固化进模型，官方的位置编码缩放在 C# 端等价计算，原始 16×16×768 学习参数另存为 positions.f32，作为第三个输入送入网络。原网络学习权重未改动。

| 文件 | SHA-256 |
| --- | --- |
| model.onnx | `7F7D61DAB5C325DB799E7314870148F1D829C9DFB3762B887C790A1C74C13D95` |
| positions.f32 | `3D937641B24BFC95EB7DFAAFBD3E768186468639ED52AA7170B6A485118712ED` |
| labels.json | `7C3CE2C2E0F2BEBB1DF47B6199EA1653705F5530313F82ADED14BC5770FE277C` |
| class_mappings.json | `AFE4810E5BD2DCA533124B443773BDA964C8A193DF528D7169DB83755765469D` |
| config.json | `20A9EDEB6BF51CA18DCBD911909A6EC2F817991F8F15CD275686EEC236A5EF0B` |
| preprocessor_config.json | `FDB14028418AFCFF00C4F50E1408A3D37FBC2C30FCAFEA3D64F3D56AEBEC794F` |

输入：pixel_values float32 [1,256,768]；pixel_attention_mask int64 [1,256]；position_embeddings float32 [1,256,768]。输出：font [1,75]、lang [1,11]、style [1,4]，均为 float32。运行时按 class_mappings.json 数字键的顺序解码字体家族，不按名称重新排序。

预处理采用官方 Siglip2ImageProcessor 的 PIL 双线性版本，保持比例搜索 16 像素补丁几何、RGB、[-1,1] 归一化、补丁内 HWC 排列、补齐至 256 个补丁并提供掩码。没有沿用 Storia 的 320×320 白色补边，也不截断到 1024。

FontID 只分类 75 个家族，不能确定库外字体。模型身份与本机字体家族、下载资源分别保存。SourceHanSerif 这个简写类别映射到本软件维护的简体中文 Source Han Serif SC 家族；这不是识别出了具体字体文件、地区版本或字重。具体字重/可变轴仍须用户核对，应用保留阅读器原有样式。

正式运行仅依赖 Microsoft.ML.OnnxRuntime 1.24.4 CPU；按需加载、单并发、intra=2/inter=1，关闭遥测与线程自旋。缺少或损坏资源时回退本机字形比较，不联网取得模型或上传截图。

软件中下载字体另用固定 Google Fonts 官方目录（修订 `1d0e46c7933245c8180fe83e47917961c913bbdb`）和原有 Adobe 思源目录。1,482 个 Google 家族只收录存在 OFL.txt、存在常规/可变字体文件且有已核对家族名称的项目。模型能识别的字体不一定允许或支持下载；微软雅黑、宋体、苹方等没有被加入通用下载目录。下载到软件私有目录，保留每款原 OFL，校验完整性与字体身份，不安装系统字体。
