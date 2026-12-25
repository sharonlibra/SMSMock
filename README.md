# SMSMock

AskForm 平台短信接口的 Mock 服务，覆盖当前实际使用的两家短信通道：

- **赛邮（Submail）** v4 短信接口：国内 / 国际、普通 / 模板短信、时间戳
- **阿里云（Aliyun Dysmsapi）**：`SendSms`（兼容 `AlibabaCloud.SDK.Dysmsapi20170525` 4.x）

用于替代真实短信通道做联调与自动化测试：不产生真实费用、不依赖外网、请求与响应可查询、支持故障注入。

主要特性：

- 接口路径、请求格式、响应结构与真实平台一致，AskForm 无需改业务代码即可对接（改地址见下文）
- **Web 管理页面**（类似 IMMock）：查看已发送短信，按手机短信界面还原展示
- 支持赛邮签名校验（normal / md5 / sha1）与故障注入（错误码 / HTTP 状态 / 延迟 / 次数）
- 请求记录、短信记录、配置均支持 HTTP API 查询
- 单项目、零外部 NuGet 依赖，支持本机运行与 Docker 部署

![界面预览](docs/ui-overview.png)

## 快速开始

需要 .NET 8 SDK：

```bash
dotnet run
```

打开 <http://localhost:18081>。默认端口 **18081**。

Docker：

```bash
docker compose up -d --build
# 访问 http://localhost:18081
```

如服务器访问 Docker Hub / `mcr.microsoft.com` 较慢，可在 `docker-compose.yml` 同目录创建 `.env` 使用镜像源：

```env
SMSMOCK_SDK_IMAGE=mcr.m.daocloud.io/dotnet/sdk:8.0
SMSMOCK_RUNTIME_IMAGE=mcr.m.daocloud.io/dotnet/aspnet:8.0
```

也可以直接构建镜像：

```bash
docker build -t smsmock:latest .
docker run -d --name smsmock -p 18081:18081 smsmock:latest
```

## Web 管理页面

- 顶部按 **全部 / 赛邮 / 阿里云** 过滤，左侧是短信列表，右侧是详情
- 新短信 2 秒轮询自动刷新，支持搜索、刷新、导出 JSON、删除、清空
- 短信详情提供：
  - **手机预览**：按手机短信界面展示。赛邮直接显示提交的短信内容；阿里云按签名 + 模板编号 + 模板参数展示
  - **原始请求**：调用方的 method / path / query / body 及当时返回
  - **短信数据**：Mock 记录的短信数据
  - **响应**：返回给调用方的原始响应 JSON
- 右上角「接入说明」内置接口清单与配置说明

## 已 Mock 的接口

### 赛邮（Submail）

| 方法 | 路径 | 用途 |
| --- | --- | --- |
| GET / POST | `/service/timestamp.json` | 获取服务端时间戳（md5 / sha1 签名时使用） |
| POST | `/sms/send.json` | 国内短信 |
| POST | `/sms/xsend.json` | 国内模板短信（`project` + `vars[key]`） |
| POST | `/internationalsms/send.json` | 国际短信 |
| POST | `/internationalsms/xsend.json` | 国际模板短信 |

请求支持 `application/x-www-form-urlencoded`（真实 Submail / AskForm 使用）以及 JSON。

以上路径同时支持加 `/submail` 前缀访问（例如 `/submail/sms/send.json`），方便把 AskForm 的 SMS 服务器地址配成 `http://<host>:18081/submail`，与真实域名区分。

阿里云接口本身不限制路径，任意前缀（如 `http://<host>:18081/aliyun` 或 `http://<host>:18081/dysmsapi.aliyuncs.com`）携带 `Action=SendSms` / `x-acs-action: SendSms` 都会处理。

成功响应：

```json
{
  "status": "success",
  "send_id": "00000000000000010000000000000001",
  "fee": "0.010",
  "sms_credits": "1"
}
```

失败响应（HTTP 200）：

```json
{
  "status": "error",
  "code": "106",
  "msg": "appid is null"
}
```

默认只校验必填参数（`appid` / `signature` / `to` / `content` 或 `project`），不校验签名，方便随便填 AppID / AppKey 联调。开启签名校验后：

- `Submail.VerifySignature = true`，并配置 `Submail.AppId`、`Submail.AppKey`
- 支持 AskForm `SubmailSender` 的三种模式：
  - `normal`（旧版）：`signature` 直接等于 AppKey
  - `md5` / `sha1`：`MD5/SHA1(appid + appkey + 排序后的参数串 + appid + appkey)`，算法与 `Web.Core/SubmailSender.cs` 一致

### 阿里云（Aliyun Dysmsapi）

| 方法 | 路径 | 用途 |
| --- | --- | --- |
| POST / GET | `/` | `Action=SendSms` 发送短信 |

AskForm 使用 `AlibabaCloud.SDK.Dysmsapi20170525` 4.x，SDK 实际发出的请求形如：

```http
POST /?PhoneNumbers=13800138000&SignName=%E9%97%AE%E6%99%BA%E9%81%93&TemplateCode=SMS_001&TemplateParam=%7B%22code%22%3A%221234%22%7D
x-acs-action: SendSms
x-acs-version: 2017-05-25
Accept: application/json
```

Mock 同时兼容：

- `Action` / `x-acs-action`（大小写不敏感）
- 业务参数放在 query string、form body 或 JSON body

成功响应：

```json
{
  "RequestId": "req-0002",
  "Code": "OK",
  "Message": "OK",
  "BizId": "900000000000000001^0"
}
```

错误响应（例如参数缺失 HTTP 400；业务/注入错误默认 HTTP 200）：

```json
{
  "RequestId": "req-0003",
  "Code": "isv.BUSINESS_LIMIT_CONTROL",
  "Message": "injected fault"
}
```

AskForm 的 `Utility.SendAliyunSMSMessage` 会取 `BizId` 作为消息 ID，失败时返回 `0` 并使用 `Message` 作为错误信息，与 Mock 的响应格式匹配。

## 接入 AskForm

> 只模拟 **AskForm → 短信平台** 的出站方向；平台回调 AskForm 的状态回调不在本服务范围内。

### 赛邮配置

AskForm 的 `SmsMessage.HandleSendSms` 根据短信服务器地址里是否包含 `submail` 选择赛邮分支；但 `Web.Core/SubmailSender.cs` 目前把 API 地址写死为 `https://api-v4.mysubmail.com`。

`AskForm_SMSServer` 配置建议：

| 字段 | 值 |
| --- | --- |
| 标题 | 任意，例如 `AskForm 赛邮 Mock` |
| SMS 服务器地址 | `https://api-v4.mysubmail.com`（必须包含 `submail` 才会命中分支） |
| 短信系统用户名 | AppID，例如 `app-mock` |
| 短信系统密码 | AppKey，例如 `key-mock` |
| Signature | 短信签名，例如 `【问智道】` |
| 附加信息 | 留空 |

让请求实际走到本服务，二选一：

1. **改代码（推荐）**：把 `SubmailSender` 里的 `API_*` 常量改成可配置的 BaseUrl，指向 `http://<mock-host>:18081`。这是最省事的方式，不涉及证书。
2. **hosts + HTTPS**：把 `api-v4.mysubmail.com` 解析到 Mock 所在机器，并让 Mock 监听 443 且提供受信任的证书：
   - hosts：`127.0.0.1 api-v4.mysubmail.com`
   - Mock 通过标准 Kestrel 环境变量启用 HTTPS，例如：
     ```bash
     ASPNETCORE_URLS=https://0.0.0.0:18443 \
     ASPNETCORE_Kestrel__Certificates__Default__Path=/certs/mock.pfx \
     ASPNETCORE_Kestrel__Certificates__Default__Password=<pfx-password> \
     dotnet SMSMock.dll
     ```
   - Docker 中映射 `443:18443` 并挂载证书，证书需被运行 AskForm 的机器信任

### 阿里云配置

AskForm 的 `SmsMessage.SendAliyunMessage` 根据短信服务器地址是否包含 `dysmsapi.aliyuncs.com` 选择阿里云分支；`Utility.CreateClient` 目前把 SDK 的 `Endpoint` 写死为 `dysmsapi.aliyuncs.com`（默认 HTTPS）。

`AskForm_SMSServer` 配置建议：

| 字段 | 值 |
| --- | --- |
| 标题 | 任意，例如 `AskForm 阿里云 Mock` |
| SMS 服务器地址 | `https://dysmsapi.aliyuncs.com`（必须包含 `dysmsapi.aliyuncs.com` 才会命中分支） |
| 短信系统用户名 | AccessKey ID，任意非空，例如 `LTAI-mock-ak` |
| 短信系统密码 | AccessKey Secret，任意非空，例如 `mock-sk` |
| Signature | 短信签名，例如 `问智道` |
| 消息 FromName | 阿里云模板编号（`TemplateCode`），例如 `SMS_001` |

让请求实际走到本服务，二选一：

1. **改代码（推荐）**：把 `Utility.CreateClient` 的 `Endpoint` 和 `Protocol` 改为可配置（例如读取短信服务器地址或配置项），指向 `http://<mock-host>:18081`。
2. **hosts + HTTPS**：把 `dysmsapi.aliyuncs.com` 解析到 Mock 所在机器，Mock 提供受信任 HTTPS 证书并监听 443（同上）。

> 两个平台认证都不校验真实 AK/SK（除非开启赛邮签名校验），填任意值即可。

## 配置

默认配置在 `appsettings.json` 的 `Mock` 节点，支持运行时通过 `POST /__admin/config` 深度合并修改（无需重启）：

```json
{
  "Mock": {
    "Port": 18081,
    "Submail": {
      "VerifySignature": false,
      "AppId": "",
      "AppKey": "",
      "DefaultFee": "0.010",
      "DefaultSmsCredits": "1",
      "ValidateRequiredParams": true
    },
    "Aliyun": {
      "ValidateRequiredParams": true
    },
    "RequestLog": {
      "Capacity": 500,
      "StoreBodies": true,
      "MaxBodyChars": 65536
    },
    "FaultInjection": {
      "Enabled": false,
      "Rules": []
    }
  }
}
```

### 故障注入

`FaultInjection.Rules` 按顺序匹配，命中后可返回平台格式的错误响应并/或延迟。字段说明：

| 字段 | 说明 |
| --- | --- |
| `Provider` | `submail` / `aliyun`，留空匹配任意 |
| `Action` | 赛邮：`sms/send`、`sms/xsend`、`internationalsms/send`、`internationalsms/xsend`；阿里云：`SendSms` |
| `PathContains` | 路径包含匹配 |
| `To` / `ToContains` | 精确 / 包含匹配接收手机号（阿里云为 `PhoneNumbers`） |
| `ContentContains` | 赛邮匹配短信内容；阿里云匹配 `TemplateParam` |
| `TemplateCode` | 精确匹配阿里云 `TemplateCode` 或赛邮 `project` |
| `Status` | 返回的 HTTP 状态码，`0` 表示平台默认（HTTP 200） |
| `Code` / `Message` | 平台错误码 / 错误信息；都不填且 `Status=0` 时仅做延迟 |
| `DelayMs` | 响应前延迟毫秒数 |
| `Times` | 生效次数，`0` 表示一直生效；达到次数后自动跳过 |

示例：让手机号 `13800138000` 的赛邮发送失败一次并延迟 500ms：

```json
{
  "FaultInjection": {
    "Enabled": true,
    "Rules": [
      {
        "Provider": "submail",
        "To": "13800138000",
        "Code": "106",
        "Message": "injected fault",
        "DelayMs": 500,
        "Times": 1
      }
    ]
  }
}
```

```bash
curl -X POST http://127.0.0.1:18081/__admin/config \
  -H 'Content-Type: application/json' \
  -d '{"FaultInjection":{"Enabled":true,"Rules":[{"Provider":"submail","To":"13800138000","Code":"106","Message":"injected fault","Times":1}]}}'
```

示例：阿里云模板 `SMS_001` 返回限流错误：

```json
{
  "FaultInjection": {
    "Enabled": true,
    "Rules": [
      {
        "Provider": "aliyun",
        "TemplateCode": "SMS_001",
        "Code": "isv.BUSINESS_LIMIT_CONTROL",
        "Message": "mock limit"
      }
    ]
  }
}
```

## 管理接口

| 方法 | 路径 | 说明 |
| --- | --- | --- |
| GET | `/` | Web 管理页面 |
| GET | `/health` | 健康检查 |
| GET | `/__admin/messages?provider=&to=&take=50` | 已接收短信，新的在前；`to` 为手机号包含匹配 |
| GET | `/__admin/messages/{messageId}` | 单条短信数据 |
| DELETE | `/__admin/messages/{messageId}` | 删除单条短信 |
| GET | `/__admin/requests?take=50` | 请求记录摘要，新的在前 |
| GET | `/__admin/requests/{id}` | 单条请求完整记录（含原始请求 / 响应） |
| GET | `/__admin/config` | 当前配置 |
| POST | `/__admin/config` | 深度合并修改配置；覆盖 `Mock` 节点或直接传节点内容均可 |
| POST | `/__admin/reset` | 清空请求 / 短信记录，重置 ID 序号与故障计数 |

短信记录里的 `requestId` 对应响应头 `X-Mock-Request-Id`，可用 `/__admin/requests/{id}` 查询完整请求与响应。

所有记录只保存在内存中，重启即清空。

> 管理接口没有鉴权，默认只用于本地/内网联调；不要把端口暴露到公网。

## Docker 说明

- 镜像内监听 `http://0.0.0.0:18081`，时区 `Asia/Shanghai`
- 可用环境变量：
  - `ASPNETCORE_URLS`：覆盖监听地址
  - `MOCK_CONFIG_FILE`：指定配置文件路径（默认读取运行目录 `appsettings.json`）
- 如需自定义配置，可在 `docker-compose.yml` 中挂载：
  ```yaml
  volumes:
    - ./appsettings.json:/app/appsettings.json:ro
  ```
- 如需通过 hosts 方式替代官方域名，需要映射 443 并挂载证书，参考上文「接入 AskForm」

## 测试

服务启动后执行冒烟脚本（需要 `curl`）：

```bash
bash scripts/smoke-http.sh
# 或
BASE=http://127.0.0.1:18081 bash scripts/smoke-http.sh
```

脚本覆盖：Web 页面、时间戳、赛邮国内 / 模板 / 国际短信、必填参数校验、阿里云 SDK v4 请求格式、阿里云 query Action、消息 / 请求记录、两家故障注入。
