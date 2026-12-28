using System;

namespace GameLogic
{
    /// <summary>
    /// 登录没成的原因：服务器回了错误码时带错误码，其余只有原因。由登录的两个入口提示，没有原因时不提示。
    /// GameClientTests 编译同一份文件，所以这里不引用 Unity 和文本模块。
    /// </summary>
    internal readonly struct LoginFailure
    {
        // 认证服务的账号错误码：账号不存在（内测下未受邀、已撤销、口令错误也回它）、口令错误。
        private const uint ACCOUNT_NOT_EXIST = 1005;
        private const uint WRONG_PASSWORD = 1006;
        // 登录页对账号错误只给一句提示，不区分原因。
        private const uint TEXT_WRONG_ACCOUNT = 51000400;

        private readonly ESessionFailure m_reason;
        private readonly uint m_errorCode;

        private LoginFailure(ESessionFailure reason, uint errorCode)
        {
            m_reason = reason;
            m_errorCode = errorCode;
        }

        public static implicit operator LoginFailure(ESessionFailure reason) => new(reason, 0);

        /// <summary>服务器回的错误；没有错误码（直接断开）时为进入服务器失败。错误码就是文本编号。</summary>
        public static LoginFailure Refused(uint errorCode) => new(ESessionFailure.EnterFailed, errorCode);

        /// <summary>认证服务对登录回的错误；账号被拒时换成统一的一句。注册和 Gate 的错误码不换，用 <see cref="Refused"/>。</summary>
        public static LoginFailure LoginRefused(uint errorCode) => Refused(IsAccountRefused(errorCode) ? TEXT_WRONG_ACCOUNT : errorCode);

        /// <summary>认证服务对登录回的错误码是不是明确拒绝了账号。</summary>
        public static bool IsAccountRefused(uint errorCode) => errorCode is ACCOUNT_NOT_EXIST or WRONG_PASSWORD;

        /// <param name="text">按文本编号取当前语言的文字。</param>
        /// <returns>要提示的文字；没有原因时为空。</returns>
        public string Describe(Func<uint, string> text) => m_errorCode != 0 ? text(m_errorCode)
            : m_reason == ESessionFailure.None ? null
            : text((uint)SessionFailure.TextOf(m_reason));
    }
}
