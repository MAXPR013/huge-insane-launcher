// HugeLauncher - 微软正版登录（设备码 + 老式 Live 通道）
// 代码来源：社区贡献者 Rod123456 的实现，原样搬入；仅做命名空间/依赖对齐。
// 链路：设备码 → refresh_token → MSA access_token → XBL → XSTS → MC login → profile
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace HugeLauncher
{    static class MicrosoftAuth
    {
        // 老通道的公开客户端 ID（Xbox 官方应用），不是我们的密钥
        const string ClientId = "00000000402b5328";
        const string Scope = "service::user.auth.xboxlive.com::MBI_SSL";

        /// <summary>给游戏参数 ${clientid} 用的客户端 ID。</summary>
        public static string ClientIdForArgs { get { return ClientId; } }

        const string DeviceCodeUrl = "https://login.live.com/oauth20_connect.srf";
        const string TokenUrl = "https://login.live.com/oauth20_token.srf";
        // ★ 是 redirect_url（下划线位置不同），老通道的字段名
        const string RedirectUrl = "https://login.live.com/oauth20_desktop.srf";
        const string XblUrl = "https://user.auth.xboxlive.com/user/authenticate";
        const string XstsUrl = "https://xsts.auth.xboxlive.com/xsts/authorize";
        const string McLoginUrl = "https://api.minecraftservices.com/authentication/login_with_xbox";
        const string McProfileUrl = "https://api.minecraftservices.com/minecraft/profile";

        static readonly JavaScriptSerializer ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        // 进行中的设备码流程：多开几个也没关系，按 flowId 取
        class Flow
        {
            public string DeviceCode;
            public string UserCode;
            public string VerificationUri;
            public int IntervalMs;
            public long ExpiresAtMs;
        }
        static readonly Dictionary<string, Flow> flows = new Dictionary<string, Flow>();
        static readonly object flowLock = new object();
        static int flowSeq;

        /// <summary>带预填验证码的授权页 —— 老通道支持 otc 自动填充，用户不用手输 8 位码。</summary>
        public static string BuildPrefilledUrl(string userCode)
        {
            if (string.IsNullOrEmpty(userCode)) return "https://www.microsoft.com/link";
            return "https://login.live.com/oauth20_remoteconnect.srf?otc=" + Uri.EscapeDataString(userCode);
        }

        public class DeviceCodeResult
        {
            public string FlowId, UserCode, VerificationUri, VerificationUriComplete, Message;
            public int ExpiresIn, IntervalMs;
        }

        /// <summary>第一步：申请设备码。</summary>
        public static DeviceCodeResult Start()
        {
            var form = new Dictionary<string, string>
            {
                { "client_id", ClientId },
                { "scope", Scope },
                { "response_type", "device_code" },
            };
            var json = PostForm(DeviceCodeUrl, form, 30000);
            if (json == null) throw new Exception("申请微软设备码失败：服务器没有返回内容");
            string deviceCode = Json.Str(json, "device_code") ?? "";
            string userCode = Json.Str(json, "user_code") ?? "";
            if (deviceCode.Length == 0 || userCode.Length == 0)
                throw new Exception("申请微软设备码失败：返回内容缺少 device_code / user_code");

            int interval = (int)Json.Long(json, "interval");
            if (interval <= 0) interval = 5;
            int expiresIn = (int)Json.Long(json, "expires_in");
            if (expiresIn <= 0) expiresIn = 900;
            string vuri = Json.Str(json, "verification_uri");
            if (string.IsNullOrEmpty(vuri)) vuri = Json.Str(json, "verification_url");
            if (string.IsNullOrEmpty(vuri)) vuri = "https://www.microsoft.com/link";

            string flowId;
            lock (flowLock)
            {
                flowId = "msa-" + DateTime.Now.Ticks.ToString("x") + "-" + (++flowSeq);
                flows[flowId] = new Flow
                {
                    DeviceCode = deviceCode,
                    UserCode = userCode,
                    VerificationUri = vuri,
                    IntervalMs = Math.Max(1000, interval * 1000),
                    ExpiresAtMs = NowMs() + expiresIn * 1000L,
                };
            }
            return new DeviceCodeResult
            {
                FlowId = flowId,
                UserCode = userCode,
                VerificationUri = vuri,
                VerificationUriComplete = BuildPrefilledUrl(userCode),
                ExpiresIn = expiresIn,
                IntervalMs = Math.Max(1000, interval * 1000),
                Message = "请在浏览器打开 " + vuri + " 并输入验证码 " + userCode,
            };
        }

        public class PollResult
        {
            public string Status;    // pending | done | error
            public string Message;
            public Account Account;
        }

        /// <summary>轮询一次设备码。pending 表示用户还没在浏览器确认。</summary>
        public static PollResult Poll(string flowId)
        {
            Flow flow;
            lock (flowLock)
            {
                if (!flows.TryGetValue(flowId, out flow))
                    return new PollResult { Status = "error", Message = "登录流程不存在或已结束，请重新点击「正版登录」" };
                if (NowMs() > flow.ExpiresAtMs)
                {
                    flows.Remove(flowId);
                    return new PollResult { Status = "error", Message = "设备码已过期，请重新获取" };
                }
            }

            var form = new Dictionary<string, string>
            {
                { "client_id", ClientId },
                { "grant_type", "urn:ietf:params:oauth:grant-type:device_code" },
                { "device_code", flow.DeviceCode },
                { "redirect_url", RedirectUrl },
            };

            Dictionary<string, object> json;
            bool pending = false, slowDown = false;
            try
            {
                json = PostFormRaw(TokenUrl, form, 30000, out pending, out slowDown);
            }
            catch (Exception ex)
            {
                // 单次网络抖动不该终止整个流程，让界面继续轮询
                return new PollResult { Status = "pending", Message = ex.Message };
            }

            if (pending)
            {
                if (slowDown)
                    lock (flowLock) flow.IntervalMs = Math.Min(30000, flow.IntervalMs + 5000);
                return new PollResult { Status = "pending" };
            }
            string refresh = json != null ? (Json.Str(json, "refresh_token") ?? "") : "";
            if (json == null || refresh.Length == 0)
            {
                lock (flowLock) flows.Remove(flowId);
                return new PollResult { Status = "error", Message = "登录失败：微软没有返回刷新令牌" };
            }

            try
            {
                var acc = CompleteLogin(refresh);
                lock (flowLock) flows.Remove(flowId);
                return new PollResult { Status = "done", Account = acc };
            }
            catch (Exception ex)
            {
                lock (flowLock) flows.Remove(flowId);
                return new PollResult { Status = "error", Message = ex.Message };
            }
        }

        /// <summary>用刷新令牌走完 XBL → XSTS → MC 登录 → profile。启动前续期也走这里。</summary>
        public static Account CompleteLogin(string refreshToken)
        {
            // ① refresh_token → MSA access_token
            var refreshForm = new Dictionary<string, string>
            {
                { "client_id", ClientId },
                { "grant_type", "refresh_token" },
                { "refresh_token", refreshToken },
                { "redirect_url", RedirectUrl },
                { "scope", Scope },
            };
            var tokenJson = PostForm(TokenUrl, refreshForm, 30000);
            string msaToken = tokenJson != null ? (Json.Str(tokenJson, "access_token") ?? "") : "";
            if (msaToken.Length == 0) throw new Exception("刷新微软令牌失败，请重新登录");
            string newRefresh = Json.Str(tokenJson, "refresh_token") ?? "";
            if (newRefresh.Length == 0) newRefresh = refreshToken;

            // ② XBL
            var xblBody = new Dictionary<string, object>
            {
                { "Properties", new Dictionary<string, object>
                    {
                        { "AuthMethod", "RPS" },
                        { "SiteName", "user.auth.xboxlive.com" },
                        { "RpsTicket", "d=" + msaToken },
                    }
                },
                { "RelyingParty", "http://auth.xboxlive.com" },
                { "TokenType", "JWT" },
            };
            var xbl = PostJson(XblUrl, xblBody);
            string xblToken = xbl != null ? (Json.Str(xbl, "Token") ?? "") : "";
            if (xblToken.Length == 0) throw new Exception("Xbox Live 认证失败：没有返回令牌");

            // ③ XSTS（换成 Minecraft 服务能认的票）
            var xstsBody = new Dictionary<string, object>
            {
                { "Properties", new Dictionary<string, object>
                    {
                        { "SandboxId", "RETAIL" },
                        { "UserTokens", new object[] { xblToken } },
                    }
                },
                { "RelyingParty", "rp://api.minecraftservices.com/" },
                { "TokenType", "JWT" },
            };
            var xsts = PostJson(XstsUrl, xstsBody);
            string xstsToken = xsts != null ? (Json.Str(xsts, "Token") ?? "") : "";
            if (xstsToken.Length == 0) throw new Exception("XSTS 授权失败：没有返回令牌");
            string uhs = ReadXui(xsts, "uhs");
            if (string.IsNullOrEmpty(uhs)) throw new Exception("XSTS 授权失败：返回内容缺少用户哈希");

            // ③b 再要一次 Xbox 的票只为拿 XUID。
            //   实测：用 rp://api.minecraftservices.com/ 换来的票，xui[0] 只有 uhs 没有 xid；
            //   换成 RelyingParty=http://xboxlive.com 才有 xid（正是 XUID）。
            //   拿不到就算了 —— 绝不能因为它阻断登录。
            string xuid = "";
            try
            {
                var xstsXuidBody = new Dictionary<string, object>
                {
                    { "Properties", new Dictionary<string, object>
                        {
                            { "SandboxId", "RETAIL" },
                            { "UserTokens", new object[] { xblToken } },
                        }
                    },
                    { "RelyingParty", "http://xboxlive.com" },
                    { "TokenType", "JWT" },
                };
                xuid = ReadXui(PostJson(XstsUrl, xstsXuidBody), "xid") ?? "";
            }
            catch { xuid = ""; }

            // ④ 换 Minecraft access token
            var mcBody = new Dictionary<string, object>
            {
                { "identityToken", "XBL3.0 x=" + uhs + ";" + xstsToken },
            };
            var mc = PostJson(McLoginUrl, mcBody);
            string mcToken = mc != null ? (Json.Str(mc, "access_token") ?? "") : "";
            if (mcToken.Length == 0) throw new Exception("获取 Minecraft 登录令牌失败");

            // ⑤ 有效期：优先用服务端给的 expires_in，拿不到才退 24 小时。
            //   ★ 不要写死 12 小时 —— qcl-pc 那边就是这么干的，结果登录满 12 小时
            //     界面就谎报「已过期」，而 token 其实还有效。
            long expiresInSec = mc != null ? Json.Long(mc, "expires_in") : 0;
            long ttlMs = expiresInSec > 0 ? expiresInSec * 1000L : 24L * 60 * 60 * 1000;

            // ⑥ profile：拿玩家名 / UUID / 皮肤 / 披风
            var profile = GetJsonWithBearer(McProfileUrl, mcToken);
            if (profile == null) throw new Exception("获取 Minecraft 账号资料失败");
            string pname = Json.Str(profile, "name") ?? "";
            if (pname.Length == 0)
                throw new Exception("这个微软账号还没有购买 Minecraft Java 版（或尚未迁移），无法用它启动游戏");

            string rawId = (Json.Str(profile, "id") ?? "").Replace("-", "");
            string uuid = rawId.Length == 32
                ? rawId.Substring(0, 8) + "-" + rawId.Substring(8, 4) + "-" + rawId.Substring(12, 4)
                  + "-" + rawId.Substring(16, 4) + "-" + rawId.Substring(20)
                : rawId;

            // ★ 皮肤在 skins（每项 id 是纹理哈希，不是字面量 "skin"），披风在新版挪到了独立的 capes 数组。
            //   按老写法 skins.find(id == "skin") 永远匹配不到 → 头像/皮肤全回落史蒂夫。
            string skinUrl = "", capeUrl = "", skinModel = "classic";
            var skins = Json.Arr(profile.ContainsKey("skins") ? profile["skins"] : null);
            if (skins != null)
            {
                foreach (var o in skins)
                {
                    var s = Json.Obj(o);
                    if (s == null) continue;
                    if ((Json.Str(s, "state") ?? "") != "ACTIVE") continue;
                    string u = Json.Str(s, "url");
                    if (string.IsNullOrEmpty(u)) continue;
                    skinUrl = u;
                    string variant = (Json.Str(s, "variant") ?? "").ToUpperInvariant();
                    skinModel = variant == "SLIM" ? "slim" : "classic";
                    break;
                }
            }
            var capes = Json.Arr(profile.ContainsKey("capes") ? profile["capes"] : null);
            if (capes != null)
            {
                foreach (var o in capes)
                {
                    var c = Json.Obj(o);
                    if (c == null) continue;
                    if ((Json.Str(c, "state") ?? "") != "ACTIVE") continue;
                    string u = Json.Str(c, "url");
                    if (!string.IsNullOrEmpty(u)) { capeUrl = u; break; }
                }
            }

            var acc = new Account();
            acc.Type = "microsoft";
            acc.Name = pname;
            acc.Uuid = uuid;
            acc.AccessToken = mcToken;
            acc.RefreshToken = newRefresh;
            acc.Xuid = xuid;
            acc.ExpiresAt = NowMs() + ttlMs;
            acc.SkinUrl = skinUrl;
            acc.CapeUrl = capeUrl;
            acc.SkinModel = skinModel;
            return acc;
        }

        /// <summary>
        /// 启动前续期：accessToken 快到期（或关键资料缺失）就用 refreshToken 换新的。
        /// 换不动不抛异常 —— 返回原账号，由调用方决定要不要提示重登。
        /// </summary>
        public static Account RefreshIfNeeded(Account acc)
        {
            if (acc == null || acc.Type != "microsoft") return acc;
            if (string.IsNullOrEmpty(acc.RefreshToken)) return acc;

            bool timeUp = acc.ExpiresAt <= 0 || acc.ExpiresAt - NowMs() <= 10L * 60 * 1000;
            bool skinMissing = string.IsNullOrEmpty(acc.SkinUrl);
            bool xuidMissing = string.IsNullOrEmpty(acc.Xuid);
            if (!timeUp && !skinMissing && !xuidMissing) return acc;

            try
            {
                var fresh = CompleteLogin(acc.RefreshToken);
                // 新资料里没有的字段保留旧的，别用空值把原来的覆盖掉
                if (string.IsNullOrEmpty(fresh.SkinUrl)) fresh.SkinUrl = acc.SkinUrl;
                if (string.IsNullOrEmpty(fresh.CapeUrl)) fresh.CapeUrl = acc.CapeUrl;
                if (string.IsNullOrEmpty(fresh.SkinModel)) fresh.SkinModel = acc.SkinModel;
                if (string.IsNullOrEmpty(fresh.Xuid)) fresh.Xuid = acc.Xuid;
                if (string.IsNullOrEmpty(fresh.Name)) fresh.Name = acc.Name;
                if (string.IsNullOrEmpty(fresh.Uuid)) fresh.Uuid = acc.Uuid;
                return fresh;
            }
            catch { return acc; }
        }

        // ---------- 底层 HTTP ----------

        static long NowMs() { return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); }

        static string ReadXui(Dictionary<string, object> token, string key)
        {
            if (token == null) return null;
            var dc = Json.Obj(token.ContainsKey("DisplayClaims") ? token["DisplayClaims"] : null);
            if (dc == null) return null;
            var xui = Json.Arr(dc.ContainsKey("xui") ? dc["xui"] : null);
            if (xui == null || xui.Count == 0) return null;
            var first = Json.Obj(xui[0]);
            if (first == null) return null;
            return Json.Str(first, key);
        }

        static string FormEncode(Dictionary<string, string> data)
        {
            var sb = new StringBuilder();
            foreach (var kv in data)
            {
                if (kv.Value == null) continue;
                if (sb.Length > 0) sb.Append('&');
                sb.Append(Uri.EscapeDataString(kv.Key)).Append('=').Append(Uri.EscapeDataString(kv.Value));
            }
            return sb.ToString();
        }

        /// <summary>POST 表单。非 2xx 抛异常（把 authorization_pending 当正常流程交给重载处理）。</summary>
        static Dictionary<string, object> PostForm(string url, Dictionary<string, string> form, int timeoutMs)
        {
            bool pending, slowDown;
            return PostFormRaw(url, form, timeoutMs, out pending, out slowDown);
        }

        static Dictionary<string, object> PostFormRaw(string url, Dictionary<string, string> form,
            int timeoutMs, out bool pending, out bool slowDown)
        {
            pending = false; slowDown = false;
            string body;
            int status = 0;
            HttpWebResponse resp = null;
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "POST";
                req.ContentType = "application/x-www-form-urlencoded";
                req.Accept = "application/json";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.UserAgent = "HugeInsaneLauncher/3.0";
                byte[] payload = Encoding.UTF8.GetBytes(FormEncode(form));
                req.ContentLength = payload.Length;
                using (var s = req.GetRequestStream()) s.Write(payload, 0, payload.Length);
                resp = (HttpWebResponse)req.GetResponse();
                status = (int)resp.StatusCode;
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) body = sr.ReadToEnd();
            }
            catch (WebException we)
            {
                var er = we.Response as HttpWebResponse;
                if (er == null) throw new Exception("连接微软登录服务器失败：" + we.Message);
                status = (int)er.StatusCode;
                try
                {
                    using (var sr = new StreamReader(er.GetResponseStream(), Encoding.UTF8)) body = sr.ReadToEnd();
                }
                catch { body = ""; }
                er.Dispose();
            }
            finally
            {
                if (resp != null) resp.Dispose();
            }

            Dictionary<string, object> json = null;
            try { if (!string.IsNullOrEmpty(body)) json = Json.Parse(body); } catch { json = null; }

            bool ok = status >= 200 && status < 300;
            if (ok) return json;

            // 微软用 400 + error 表示「还没确认」—— 这是正常流程，不是错误
            string errCode = json != null ? (Json.Str(json, "error") ?? "") : "";
            string lower = (body ?? "").ToLowerInvariant();
            if (errCode == "authorization_pending" || lower.Contains("authorization_pending"))
            {
                pending = true;
                return json;
            }
            if (errCode == "slow_down" || lower.Contains("slow_down"))
            {
                pending = true; slowDown = true;
                return json;
            }

            string msg;
            if (status == 503 || status == 502 || status == 504)
                msg = "登录超时：微软服务器繁忙或网络不稳定，请稍后重试";
            else if (status == 401 || status == 403)
                msg = "登录失败：授权被拒绝，请重新获取设备码";
            else if (status == 400)
                msg = "设备码已失效，请重新获取";
            else
                msg = "登录失败（错误码 " + status + "），请稍后重试";
            throw new Exception(msg);
        }

        static Dictionary<string, object> PostJson(string url, Dictionary<string, object> payload)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.ContentType = "application/json";
            req.Accept = "application/json";
            req.Timeout = 30000;
            req.ReadWriteTimeout = 30000;
            req.UserAgent = "HugeInsaneLauncher/3.0";
            byte[] raw = Encoding.UTF8.GetBytes(ser.Serialize(payload));
            req.ContentLength = raw.Length;

            HttpWebResponse resp;
            string body = "";
            try
            {
                using (var s = req.GetRequestStream()) s.Write(raw, 0, raw.Length);
                resp = (HttpWebResponse)req.GetResponse();
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) body = sr.ReadToEnd();
                resp.Dispose();
            }
            catch (WebException we)
            {
                var er = we.Response as HttpWebResponse;
                if (er == null) throw new Exception("连接 Xbox Live 失败：" + we.Message);
                try
                {
                    using (var sr = new StreamReader(er.GetResponseStream(), Encoding.UTF8)) body = sr.ReadToEnd();
                }
                catch { }
                int code = (int)er.StatusCode;
                er.Dispose();

                // Xbox 的 XErr 是给人看的关键：这几个码最常见，翻译成人话
                string xerr = "";
                try
                {
                    var ej = Json.Parse(body);
                    if (ej != null) xerr = Json.Str(ej, "XErr") ?? "";
                }
                catch { }
                string msg;
                if (xerr == "2148916233") msg = "该微软账号还没有 Xbox 档案，请先在 xbox.com 创建档案后重试";
                else if (xerr == "2148916235") msg = "该账号所在地区不支持 Xbox Live";
                else if (xerr == "2148916238") msg = "该账号是未成年账号，需要家长同意后才能登录";
                else if (xerr.Length > 0) msg = "Xbox Live 拒绝了请求（XErr " + xerr + "）";
                else msg = "Xbox Live 拒绝了请求（HTTP " + code + "）";
                throw new Exception(msg);
            }

            try { return Json.Parse(body); } catch { return null; }
        }

        static Dictionary<string, object> GetJsonWithBearer(string url, string bearer)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Accept = "application/json";
            req.Timeout = 30000;
            req.UserAgent = "HugeInsaneLauncher/3.0";
            req.Headers.Add("Authorization", "Bearer " + bearer);
            HttpWebResponse resp;
            string body;
            try
            {
                resp = (HttpWebResponse)req.GetResponse();
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) body = sr.ReadToEnd();
                resp.Dispose();
            }
            catch (WebException we)
            {
                var er = we.Response as HttpWebResponse;
                if (er == null) throw new Exception("连接 Minecraft 服务失败：" + we.Message);
                int code = (int)er.StatusCode;
                er.Dispose();
                if (code == 404)
                    throw new Exception("这个微软账号还没有购买 Minecraft Java 版（或尚未迁移），无法用它启动游戏");
                throw new Exception("获取 Minecraft 账号资料失败（HTTP " + code + "）");
            }
            try { return Json.Parse(body); } catch { return null; }
        }
    }
}
