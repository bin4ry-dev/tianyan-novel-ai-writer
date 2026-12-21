# 天衍开源版 · 第三方版权与许可声明

天衍的项目许可见 [LICENSE](LICENSE)。下列软件、数据和标识由各自的权利人保留相应权利，适用各自的许可条款。本文按软件包声明和上游许可列出版本、署名与许可原文。

## 随附数据、模型与图标

| 资源 | 来源与许可说明 |
|---|---|
| 模型能力数据 | 取自 `models.dev`，经筛选和格式整理。Copyright (c) 2025 models.dev。适用下文的 MIT 许可。 |
| 本地语义检索模型与词表 | DMetaSoul 发布的 `Dmeta-embedding-zh-small` 基础模型采用 Apache-2.0。随附版本标识为 `Dmeta-embedding-zh-small-int8`，包含 ONNX 模型和词表。量化文件的转换来源、变更记录和词表的具体授权需按实际文件单独核对。 |
| 应用图标、服务商图标与名称 | 图形、商标及名称的权利归各自权利人所有。服务商标识用于辨认服务，列出名称不表示服务商认可或赞助本项目。图标文件的使用及再分发须符合相应授权和品牌规范。 |

## 主程序直接引用的软件包

主程序直接引用 26 个软件包。下表的署名列保留上游版权声明，未单列版权声明的包列出发布者或贡献者。相同的许可条款在文末集中列出。

| 软件包 | 版本 | 许可 | 版权或署名 |
|---|---|---|---|
| `AngleSharp` | 1.8.2 | MIT | Copyright 2013-2026, AngleSharp. |
| `Anthropic` | 12.44.0 | MIT | Copyright 2026 Anthropic |
| `AvalonEdit` | 6.3.0.90 | MIT | Copyright (c) 2000-2023 AlphaSierraPapa for the SharpDevelop Team |
| `CommunityToolkit.Mvvm` | 8.4.2 | MIT | Copyright © .NET Foundation and Contributors. All rights reserved. |
| `gong-wpf-dragdrop` | 4.0.0 | BSD-3-Clause | Copyright © 2013 - 2024 GongSolutions.WPF.DragDrop。完整声明见下文。 |
| `Google.GenAI` | 1.20.0 | Apache-2.0 | Google LLC |
| `H.NotifyIcon.Wpf` | 2.4.1 | MIT | Copyright (c) 2020 havendv |
| `MdXaml` | 1.27.0 | MIT | Copyright (c) 2010 Bevan Arps, 2020 whistyun |
| `Microsoft.Agents.AI` | 1.19.0 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Agents.AI.Workflows` | 1.19.0 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Data.Sqlite` | 10.0.11 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Extensions.AI` | 10.9.0 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Extensions.AI.OpenAI` | 10.9.0 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Extensions.DependencyInjection` | 10.0.11 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Extensions.Logging` | 10.0.11 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.ML.OnnxRuntime` | 1.25.1 | MIT | Copyright (c) Microsoft Corporation |
| `Microsoft.ML.Tokenizers` | 2.0.0 | MIT | Copyright (c) .NET Foundation and Contributors. All rights reserved. |
| `Notification.Wpf` | 11.0.0 | MIT | Copyright (c) 2020 Platonenkov |
| `OpenAI` | 2.12.0 | MIT | Copyright (c) 2026 OpenAI (https://openai.com) |
| `Serilog` | 4.4.0 | Apache-2.0 | Copyright © Serilog Contributors |
| `Serilog.Extensions.Logging` | 10.0.0 | Apache-2.0 | Microsoft, Serilog Contributors |
| `Serilog.Sinks.Async` | 2.1.0 | Apache-2.0 | Jezz Santos, Serilog Contributors |
| `Serilog.Sinks.Console` | 6.1.1 | Apache-2.0 | Serilog Contributors |
| `Serilog.Sinks.File` | 7.0.0 | Apache-2.0 | Serilog Contributors |
| `SmartReader` | 0.11.1 | Apache-2.0 | Strumenta；Gabriele Tomassetti |
| `System.Threading.RateLimiting` | 10.0.11 | MIT | © Microsoft Corporation. All rights reserved. |

## 主程序间接引用的软件包

以下 39 个包由主程序依赖引入。实际随程序分发的文件取决于目标平台和打包方式。

| 软件包 | 版本 | 许可 | 版权或署名 |
|---|---|---|---|
| `Google.Apis` | 1.69.0 | Apache-2.0 | Copyright 2021 Google LLC |
| `Google.Apis.Auth` | 1.69.0 | Apache-2.0 | Copyright 2021 Google LLC |
| `Google.Apis.Core` | 1.69.0 | Apache-2.0 | Copyright 2021 Google LLC |
| `Google.Protobuf` | 3.30.2 | BSD-3-Clause | Copyright 2015, Google Inc. 完整声明见下文。 |
| `H.GeneratedIcons.System.Drawing` | 2.4.1 | MIT | Copyright (c) 2020 havendv |
| `H.NotifyIcon` | 2.4.1 | MIT | Copyright (c) 2020 havendv |
| `MdXaml.Plugins` | 1.27.0 | MIT | Copyright (c) 2022 whistyun |
| `Microsoft.Agents.AI.Abstractions` | 1.19.0 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Data.Sqlite.Core` | 10.0.11 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Extensions.AI.Abstractions` | 10.9.0 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Extensions.AI.Evaluation` | 10.9.0 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Extensions.Caching.Abstractions` | 10.0.11 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Extensions.Compliance.Abstractions` | 10.5.0 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Extensions.Configuration.Abstractions` | 10.0.3 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Extensions.DependencyInjection.Abstractions` | 10.0.11 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Extensions.Diagnostics.Abstractions` | 10.0.3 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Extensions.FileProviders.Abstractions` | 10.0.3 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Extensions.FileSystemGlobbing` | 10.0.6 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Extensions.Hosting.Abstractions` | 10.0.3 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Extensions.Logging.Abstractions` | 10.0.11 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Extensions.ObjectPool` | 10.0.6 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Extensions.Options` | 10.0.11 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Extensions.Primitives` | 10.0.11 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Extensions.VectorData.Abstractions` | 10.7.0 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.ML.OnnxRuntime.Managed` | 1.25.1 | MIT | Copyright (c) Microsoft Corporation |
| `Microsoft.Xaml.Behaviors.Wpf` | 1.1.142 | MIT | © Microsoft Corporation. All rights reserved. |
| `MimeTypes` | 2.5.2 | Apache-2.0 | Copyright © Kristian Hellang 2024 |
| `Newtonsoft.Json` | 13.0.3 | MIT | Copyright (c) 2007 James Newton-King；Copyright © James Newton-King 2008 |
| `Notification.CoreUI` | 11.0.0 | MIT | Copyright (c) 2020 Platonenkov |
| `OpenTelemetry.Api` | 1.15.3 | Apache-2.0 | Copyright The OpenTelemetry Authors |
| `SQLitePCLRaw.bundle_e_sqlite3` | 2.1.12 | Apache-2.0 | Copyright 2014-2024 SourceGear, LLC |
| `SQLitePCLRaw.core` | 2.1.12 | Apache-2.0 | Copyright 2014-2024 SourceGear, LLC |
| `SQLitePCLRaw.lib.e_sqlite3` | 2.1.12 | Apache-2.0 | Copyright 2014-2024 SourceGear, LLC |
| `SQLitePCLRaw.provider.e_sqlite3` | 2.1.12 | Apache-2.0 | Copyright 2014-2024 SourceGear, LLC |
| `System.ClientModel` | 1.14.0 | MIT | © Microsoft Corporation. All rights reserved. |
| `System.Management` | 7.0.2 | MIT | Copyright (c) .NET Foundation and Contributors. All rights reserved. |
| `System.Memory.Data` | 10.0.3 | MIT | © Microsoft Corporation. All rights reserved. |
| `System.Numerics.Tensors` | 10.0.11 | MIT | © Microsoft Corporation. All rights reserved. |
| `System.ValueTuple` | 4.6.2 | MIT | © Microsoft Corporation. All rights reserved. |

## 测试工具

以下 16 个包仅由测试项目额外引入。其中 `xunit.v3` 为直接依赖，其余为间接依赖。

| 软件包 | 版本 | 许可 | 版权或署名 |
|---|---|---|---|
| `Microsoft.ApplicationInsights` | 2.23.0 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Bcl.AsyncInterfaces` | 6.0.0 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Testing.Extensions.Telemetry` | 1.9.1 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Testing.Extensions.TrxReport.Abstractions` | 1.9.1 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Testing.Platform` | 1.9.1 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Testing.Platform.MSBuild` | 1.9.1 | MIT | © Microsoft Corporation. All rights reserved. |
| `Microsoft.Win32.Registry` | 5.0.0 | MIT | © Microsoft Corporation. All rights reserved. |
| `xunit.analyzers` | 1.27.0 | Apache-2.0 | Copyright (C) .NET Foundation |
| `xunit.v3` | 3.2.2 | Apache-2.0 | Copyright (C) .NET Foundation |
| `xunit.v3.assert` | 3.2.2 | Apache-2.0 | Copyright (C) .NET Foundation |
| `xunit.v3.common` | 3.2.2 | Apache-2.0 | Copyright (C) .NET Foundation |
| `xunit.v3.core.mtp-v1` | 3.2.2 | Apache-2.0 | Copyright (C) .NET Foundation |
| `xunit.v3.extensibility.core` | 3.2.2 | Apache-2.0 | Copyright (C) .NET Foundation |
| `xunit.v3.mtp-v1` | 3.2.2 | Apache-2.0 | Copyright (C) .NET Foundation |
| `xunit.v3.runner.common` | 3.2.2 | Apache-2.0 | Copyright (C) .NET Foundation |
| `xunit.v3.runner.inproc.console` | 3.2.2 | Apache-2.0 | Copyright (C) .NET Foundation |

## 再分发说明

分发源码或程序时，请保留所含第三方材料适用的版权声明、许可文本和免责声明。若修改了适用 Apache-2.0 的文件，应按该许可注明变更，并保留适用的上游 `NOTICE` 声明。

部分组件还包含其他作者的代码。分发这些组件时，请同时保留对应版本中适用的附加声明，例如 CommunityToolkit、ONNX Runtime、ML.NET、OpenTelemetry 和部分 .NET 组件所附的 `ThirdPartyNotices.txt` 或 `THIRD-PARTY-NOTICES.TXT`。随程序分发 .NET 运行时时，还应保留该运行时随附的许可和第三方声明。本文列出软件包级许可，内含材料的单独条款仍然适用。

## MIT 许可

以下条款与上表及模型能力数据中各自的版权声明共同适用。CommunityToolkit.Mvvm 的随包文本单独列在下一节。

```text
MIT License

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### CommunityToolkit.Mvvm

```text
.NET Community Toolkit

Copyright © .NET Foundation and Contributors

All rights reserved.

MIT License (MIT)

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the “Software”), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED *AS IS*, WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NON-INFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

## BSD 三条款许可

### gong-wpf-dragdrop

```text
BSD 3-Clause License

Copyright (c) Jan Karger, Steven Kirk and Contributors. All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

* Redistributions of source code must retain the above copyright notice, this
  list of conditions and the following disclaimer.

* Redistributions in binary form must reproduce the above copyright notice,
  this list of conditions and the following disclaimer in the documentation
  and/or other materials provided with the distribution.

* Neither the name of gong-wpf-dragdrop nor the names of its
  contributors may be used to endorse or promote products derived from
  this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE
FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY,
OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

### Google.Protobuf

```text
Copyright 2008 Google Inc.  All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are
met:

    * Redistributions of source code must retain the above copyright
notice, this list of conditions and the following disclaimer.
    * Redistributions in binary form must reproduce the above
copyright notice, this list of conditions and the following disclaimer
in the documentation and/or other materials provided with the
distribution.
    * Neither the name of Google Inc. nor the names of its
contributors may be used to endorse or promote products derived from
this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT
OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

Code generated by the Protocol Buffer compiler is owned by the owner
of the input file used when generating it.  This code is not
standalone and requires a support library to be linked with it.  This
support library is itself covered by the above license.
```

## Apache 许可 2.0

```text
                                 Apache License
                           Version 2.0, January 2004
                        http://www.apache.org/licenses/

   TERMS AND CONDITIONS FOR USE, REPRODUCTION, AND DISTRIBUTION

   1. Definitions.

      "License" shall mean the terms and conditions for use, reproduction,
      and distribution as defined by Sections 1 through 9 of this document.

      "Licensor" shall mean the copyright owner or entity authorized by
      the copyright owner that is granting the License.

      "Legal Entity" shall mean the union of the acting entity and all
      other entities that control, are controlled by, or are under common
      control with that entity. For the purposes of this definition,
      "control" means (i) the power, direct or indirect, to cause the
      direction or management of such entity, whether by contract or
      otherwise, or (ii) ownership of fifty percent (50%) or more of the
      outstanding shares, or (iii) beneficial ownership of such entity.

      "You" (or "Your") shall mean an individual or Legal Entity
      exercising permissions granted by this License.

      "Source" form shall mean the preferred form for making modifications,
      including but not limited to software source code, documentation
      source, and configuration files.

      "Object" form shall mean any form resulting from mechanical
      transformation or translation of a Source form, including but
      not limited to compiled object code, generated documentation,
      and conversions to other media types.

      "Work" shall mean the work of authorship, whether in Source or
      Object form, made available under the License, as indicated by a
      copyright notice that is included in or attached to the work
      (an example is provided in the Appendix below).

      "Derivative Works" shall mean any work, whether in Source or Object
      form, that is based on (or derived from) the Work and for which the
      editorial revisions, annotations, elaborations, or other modifications
      represent, as a whole, an original work of authorship. For the purposes
      of this License, Derivative Works shall not include works that remain
      separable from, or merely link (or bind by name) to the interfaces of,
      the Work and Derivative Works thereof.

      "Contribution" shall mean any work of authorship, including
      the original version of the Work and any modifications or additions
      to that Work or Derivative Works thereof, that is intentionally
      submitted to Licensor for inclusion in the Work by the copyright owner
      or by an individual or Legal Entity authorized to submit on behalf of
      the copyright owner. For the purposes of this definition, "submitted"
      means any form of electronic, verbal, or written communication sent
      to the Licensor or its representatives, including but not limited to
      communication on electronic mailing lists, source code control systems,
      and issue tracking systems that are managed by, or on behalf of, the
      Licensor for the purpose of discussing and improving the Work, but
      excluding communication that is conspicuously marked or otherwise
      designated in writing by the copyright owner as "Not a Contribution."

      "Contributor" shall mean Licensor and any individual or Legal Entity
      on behalf of whom a Contribution has been received by Licensor and
      subsequently incorporated within the Work.

   2. Grant of Copyright License. Subject to the terms and conditions of
      this License, each Contributor hereby grants to You a perpetual,
      worldwide, non-exclusive, no-charge, royalty-free, irrevocable
      copyright license to reproduce, prepare Derivative Works of,
      publicly display, publicly perform, sublicense, and distribute the
      Work and such Derivative Works in Source or Object form.

   3. Grant of Patent License. Subject to the terms and conditions of
      this License, each Contributor hereby grants to You a perpetual,
      worldwide, non-exclusive, no-charge, royalty-free, irrevocable
      (except as stated in this section) patent license to make, have made,
      use, offer to sell, sell, import, and otherwise transfer the Work,
      where such license applies only to those patent claims licensable
      by such Contributor that are necessarily infringed by their
      Contribution(s) alone or by combination of their Contribution(s)
      with the Work to which such Contribution(s) was submitted. If You
      institute patent litigation against any entity (including a
      cross-claim or counterclaim in a lawsuit) alleging that the Work
      or a Contribution incorporated within the Work constitutes direct
      or contributory patent infringement, then any patent licenses
      granted to You under this License for that Work shall terminate
      as of the date such litigation is filed.

   4. Redistribution. You may reproduce and distribute copies of the
      Work or Derivative Works thereof in any medium, with or without
      modifications, and in Source or Object form, provided that You
      meet the following conditions:

      (a) You must give any other recipients of the Work or
          Derivative Works a copy of this License; and

      (b) You must cause any modified files to carry prominent notices
          stating that You changed the files; and

      (c) You must retain, in the Source form of any Derivative Works
          that You distribute, all copyright, patent, trademark, and
          attribution notices from the Source form of the Work,
          excluding those notices that do not pertain to any part of
          the Derivative Works; and

      (d) If the Work includes a "NOTICE" text file as part of its
          distribution, then any Derivative Works that You distribute must
          include a readable copy of the attribution notices contained
          within such NOTICE file, excluding those notices that do not
          pertain to any part of the Derivative Works, in at least one
          of the following places: within a NOTICE text file distributed
          as part of the Derivative Works; within the Source form or
          documentation, if provided along with the Derivative Works; or,
          within a display generated by the Derivative Works, if and
          wherever such third-party notices normally appear. The contents
          of the NOTICE file are for informational purposes only and
          do not modify the License. You may add Your own attribution
          notices within Derivative Works that You distribute, alongside
          or as an addendum to the NOTICE text from the Work, provided
          that such additional attribution notices cannot be construed
          as modifying the License.

      You may add Your own copyright statement to Your modifications and
      may provide additional or different license terms and conditions
      for use, reproduction, or distribution of Your modifications, or
      for any such Derivative Works as a whole, provided Your use,
      reproduction, and distribution of the Work otherwise complies with
      the conditions stated in this License.

   5. Submission of Contributions. Unless You explicitly state otherwise,
      any Contribution intentionally submitted for inclusion in the Work
      by You to the Licensor shall be under the terms and conditions of
      this License, without any additional terms or conditions.
      Notwithstanding the above, nothing herein shall supersede or modify
      the terms of any separate license agreement you may have executed
      with Licensor regarding such Contributions.

   6. Trademarks. This License does not grant permission to use the trade
      names, trademarks, service marks, or product names of the Licensor,
      except as required for reasonable and customary use in describing the
      origin of the Work and reproducing the content of the NOTICE file.

   7. Disclaimer of Warranty. Unless required by applicable law or
      agreed to in writing, Licensor provides the Work (and each
      Contributor provides its Contributions) on an "AS IS" BASIS,
      WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or
      implied, including, without limitation, any warranties or conditions
      of TITLE, NON-INFRINGEMENT, MERCHANTABILITY, or FITNESS FOR A
      PARTICULAR PURPOSE. You are solely responsible for determining the
      appropriateness of using or redistributing the Work and assume any
      risks associated with Your exercise of permissions under this License.

   8. Limitation of Liability. In no event and under no legal theory,
      whether in tort (including negligence), contract, or otherwise,
      unless required by applicable law (such as deliberate and grossly
      negligent acts) or agreed to in writing, shall any Contributor be
      liable to You for damages, including any direct, indirect, special,
      incidental, or consequential damages of any character arising as a
      result of this License or out of the use or inability to use the
      Work (including but not limited to damages for loss of goodwill,
      work stoppage, computer failure or malfunction, or any and all
      other commercial damages or losses), even if such Contributor
      has been advised of the possibility of such damages.

   9. Accepting Warranty or Additional Liability. While redistributing
      the Work or Derivative Works thereof, You may choose to offer,
      and charge a fee for, acceptance of support, warranty, indemnity,
      or other liability obligations and/or rights consistent with this
      License. However, in accepting such obligations, You may act only
      on Your own behalf and on Your sole responsibility, not on behalf
      of any other Contributor, and only if You agree to indemnify,
      defend, and hold each Contributor harmless for any liability
      incurred by, or claims asserted against, such Contributor by reason
      of your accepting any such warranty or additional liability.

   END OF TERMS AND CONDITIONS

   APPENDIX: How to apply the Apache License to your work.

      To apply the Apache License to your work, attach the following
      boilerplate notice, with the fields enclosed by brackets "[]"
      replaced with your own identifying information. (Don't include
      the brackets!)  The text should be enclosed in the appropriate
      comment syntax for the file format. We also recommend that a
      file or class name and description of purpose be included on the
      same "printed page" as the copyright notice for easier
      identification within third-party archives.

   Copyright [yyyy] [name of copyright owner]

   Licensed under the Apache License, Version 2.0 (the "License");
   you may not use this file except in compliance with the License.
   You may obtain a copy of the License at

       http://www.apache.org/licenses/LICENSE-2.0

   Unless required by applicable law or agreed to in writing, software
   distributed under the License is distributed on an "AS IS" BASIS,
   WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
   See the License for the specific language governing permissions and
   limitations under the License.
```
