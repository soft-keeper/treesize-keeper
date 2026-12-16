# TreesizeKeeper 测试签名证书

本目录保存用于小范围安装测试的默认代码签名证书，**仅用于内部测试，不能用于公开发布**。

| 项目 | 内容 |
| --- | --- |
| 主体 | `CN=TreesizeKeeper Test Signing, O=TreesizeKeeper, C=CN` |
| 类型 | 自签名代码签名证书（RSA 3072 / SHA-256，EKU: Code Signing） |
| SHA-1 指纹 | `77730834A245FF165B29D56E4D0B28795D9B2BE3` |
| 有效期 | 2026-12-15 至 2031-12-16 |
| 私钥文件 | `treesizekeeper-test.pfx`（PKCS#12） |
| 公钥文件 | `treesizekeeper-test.cer`（DER） |
| PFX 密码 | `TreesizeKeeper-Test-2026` |

`build-installer.bat` 默认使用该证书对应用程序、安装包与卸载程序签名；可通过环境变量
`TREESIZEKEEPER_CERT_PASSWORD` 覆盖密码。仅构建未签名安装包时运行
`build-installer.bat --unsigned`。

## 在测试机上信任证书

自签名证书默认不受 Windows 信任。在用于小范围测试的机器上，以管理员身份运行：

```bat
installer\certs\trust-test-cert.bat
```

该脚本会把 `treesizekeeper-test.cer` 加入本机的“受信任的根证书颁发机构”和“受信任的发布者”，
之后安装包会显示由 `TreesizeKeeper Test Signing` 签名。测试完成后可移除：

```powershell
Get-ChildItem Cert:\LocalMachine\Root\77730834A245FF165B29D56E4D0B28795D9B2BE3 | Remove-Item
Get-ChildItem Cert:\LocalMachine\TrustedPublisher\77730834A245FF165B29D56E4D0B28795D9B2BE3 | Remove-Item
```

> 注意：该证书没有公开信任链与信誉积累，未导入证书的机器或 Internet 下载场景仍可能出现
> “未知发布者” / SmartScreen 提示。正式对外发布请改用受信任 CA 颁发的代码签名证书，
> 并通过环境变量提供对应 PFX 与密码，或扩展 `build-installer.bat` 的签名参数。
