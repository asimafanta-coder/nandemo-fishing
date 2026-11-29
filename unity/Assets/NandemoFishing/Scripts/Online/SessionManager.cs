// オンラインの部屋づくり（Unity 6 の Multiplayer Services：セッション＋リレー）。
// ・部屋を作ると「招待コード」（6文字くらい）が出る → 友だちに送る → 友だちはコードを入れて参加
// ・リレー経由なので、自分のIPアドレスを相手に教えずにつながる
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Services.Multiplayer;
using UnityEngine;

namespace NandemoFishing.Online
{
    public class SessionManager : MonoBehaviour
    {
        public static SessionManager I { get; private set; }
        public int maxPlayers = 8;
        public ISession Session { get; private set; }
        public string InviteCode => Session?.Code;
        public event Action<string> Status;

        void Awake() { I = this; }

        /// <summary>部屋を作る（自分がホストになる）。招待コードを返す。</summary>
        public async Task<string> Host(bool isPrivate = true)
        {
            var opts = new SessionOptions { MaxPlayers = maxPlayers, IsPrivate = isPrivate, Name = Settings.Cur.nickname + "の釣り場" }.WithRelayNetwork();
            Session = await MultiplayerService.Instance.CreateSessionAsync(opts);
            Status?.Invoke("部屋を作った。招待コード：" + Session.Code);
            return Session.Code;
        }

        /// <summary>招待コードで参加する。</summary>
        public async Task Join(string code)
        {
            code = (code ?? "").Trim().ToUpperInvariant();
            if (code.Length < 4 || code.Length > 12) { Status?.Invoke("招待コードが正しくない"); return; }
            Session = await MultiplayerService.Instance.JoinSessionByCodeAsync(code);
            Status?.Invoke("参加した！");
        }

        /// <summary>部屋の一覧から選んで参加する。</summary>
        public async Task JoinById(string id)
        {
            Session = await MultiplayerService.Instance.JoinSessionByIdAsync(id);
            Status?.Invoke("参加した！");
        }

        /// <summary>公開されている部屋の一覧。</summary>
        public async Task<IList<ISessionInfo>> List()
        {
            var r = await MultiplayerService.Instance.QuerySessionsAsync(new QuerySessionsOptions());
            return r.Sessions;
        }

        public async Task Leave() { if (Session != null) { await Session.LeaveAsync(); Session = null; Status?.Invoke("部屋から出た"); } }

        /// <summary>ゲーム内の「招待」ボタン：コードをコピーして、送る文章を作る。</summary>
        public string CopyInvite()
        {
            if (Session == null) return null;
            var text = $"「なんでも釣りゲーム」で一緒に釣りしよう！ 招待コード：{Session.Code}";
            GUIUtility.systemCopyBuffer = text; return text;
        }
    }
}
