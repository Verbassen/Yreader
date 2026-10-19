# Storia 字体分类资源

- 官方模型：[storia/font-classify-onnx](https://huggingface.co/storia/font-classify-onnx/tree/86a4e773157cfc4db41844742851385bd5e5d1ca)
- 固定修订：`86a4e773157cfc4db41844742851385bd5e5d1ca`（2024-03-09）。应用不访问 main，不自动下载或更新模型。
- 官方模型卡声明许可为 MIT，原始 `README.md` 随包保留；这个修订没有独立 LICENSE 文件。未为上游虚构版权声明。
- 参考实现：[infer_pretrained.py](https://github.com/Storia-AI/font-classify/blob/1b9215934e62909f1e6bbef27c1dd9d1c0c38b30/infer_pretrained.py)、同修订 `train.py`。GitHub 修订 `1b9215934e62909f1e6bbef27c1dd9d1c0c38b30`。
- CPU 运行库：Microsoft.ML.OnnxRuntime 1.24.4，MIT；运行库许可和第三方声明在应用的 `licenses/onnxruntime`。

| 文件 | SHA-256 |
| --- | --- |
| model.onnx | `44AA3D46804AA55B7841A0EB6DCC9BB72BADD6D01645E5C7448A70525655B7B6` |
| model_config.yaml | `EB33DD3ED758879CF555923AE1C5AF08F067995EEE4EBD54D269CFB4ED905F79` |
| fonts_mapping.yaml | `54678C2A265DFE68AFEAC5BB8938F084B66A3E413B3E95DD7EDB5F9D4EA706A9` |
| labels.json | `CDC39386C991854AF75457414BD2F1C2AEE70E7469A56FD87D56703A9A273D85` |

应用内固定上述四项摘要；损坏、错配时回退本机比较。`manifest.json` 另外记录文件大小和原模型卡摘要。

`labels.json` 是开发验证工具按 `model_config.yaml` 的 **classnames 原顺序**生成的身份元数据。3473 个输出类别，字体映射文件有 3475 项，不能用映射字典排序替代类别顺序。官方 GitHub TSV 直接覆盖 3363 个类别；另有 101 项只在字体家族唯一规范拼写对应时补充家族名，9 项无可靠家族映射，保留类别/文件名并按未安装处理。官方 TSV 自身的 `NONE` 家族也不会映射到本机替代字体。

模型输出细化到文件、字重及可变轴，Yreader 原有样式流程只选择家族并保留原阅读样式。已安装家族的常规字形比较会明确限定为家族级复核，不声称具体字重、轴值或字体身份已确认。未安装字体不借用其他家族作原字体预览；不新增通用字体下载。

模型并未在本轮中文样本上证明有效。所有输出均为未确认推测，可能不在模型库内。softmax 不作为准确率展示。

将本资源目录置于 EXE 旁的 `Models/font-classify`。直接运行版已经配置；安装包和便携应用包另配离线模型 ZIP，以保留各小于 100 MB 的原有约束。日常运行不需要 Python、网络或 GPU。
