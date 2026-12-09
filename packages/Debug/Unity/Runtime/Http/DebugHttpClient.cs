using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Debug.Http
{
    /// <summary>
    /// <see cref="DebugHttpClient"/> が返す HTTP 応答
    /// </summary>
    public sealed class DebugHttpResponse
    {
        /// <summary>
        /// <see cref="DebugHttpResponse"/> クラスの新しいインスタンスの初期化
        /// </summary>
        /// <param name="statusCode">サーバーが返した HTTP ステータスコード</param>
        /// <param name="body">生の応答本文テキスト</param>
        public DebugHttpResponse(HttpStatusCode statusCode, string body)
        {
            StatusCode = statusCode;
            Body = body ?? string.Empty;
        }

        /// <summary>
        /// 応答の HTTP ステータスコードの取得
        /// </summary>
        public HttpStatusCode StatusCode { get; }

        /// <summary>
        /// 応答が 2xx の成功ステータスコードを持つかどうかを示す値の取得
        /// </summary>
        public bool IsSuccessStatusCode => (int)StatusCode >= 200 && (int)StatusCode <= 299;

        /// <summary>
        /// 生の応答本文テキストの取得
        /// </summary>
        public string Body { get; }
    }

    /// <summary>
    /// <see cref="DebugHttpServer"/> と通信するための認証付き HTTP クライアント
    /// </summary>
    public sealed class DebugHttpClient : IDisposable
    {
        private readonly HttpClient _httpClient;
        private readonly AuthenticationHeaderValue _authorizationHeader;
        private readonly bool _ownsHttpClient;

        /// <summary>
        /// 新しく所有する <see cref="HttpClient"/> インスタンスを使った新しい <see cref="DebugHttpClient"/> の初期化
        /// </summary>
        /// <param name="baseAddress">対象の <see cref="DebugHttpServer"/> のベース URI</param>
        /// <param name="token">Bearer 認証トークン</param>
        public DebugHttpClient(Uri baseAddress, string token)
            : this(
                new HttpClient { BaseAddress = baseAddress ?? throw new ArgumentNullException(nameof(baseAddress)) },
                token,
                ownsHttpClient: true
            ) { }

        /// <summary>
        /// 既存の <see cref="HttpClient"/> インスタンスを使った新しい <see cref="DebugHttpClient"/> の初期化
        /// </summary>
        /// <param name="httpClient">使用する <see cref="HttpClient"/>（<see cref="HttpClient.BaseAddress"/> の設定が必須）</param>
        /// <param name="token">Bearer 認証トークン</param>
        /// <param name="ownsHttpClient">このクライアントの破棄時に <paramref name="httpClient"/> も破棄するかどうか</param>
        public DebugHttpClient(HttpClient httpClient, string token, bool ownsHttpClient = false)
        {
            _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
            if (_httpClient.BaseAddress is null)
            {
                throw new ArgumentException("HttpClient.BaseAddress must not be null.", nameof(httpClient));
            }

            if (string.IsNullOrWhiteSpace(token))
            {
                throw new ArgumentException("Token must not be empty.", nameof(token));
            }

            _authorizationHeader = new AuthenticationHeaderValue("Bearer", token);
            _ownsHttpClient = ownsHttpClient;
        }

        /// <summary>
        /// 現在のホスト状態の取得
        /// </summary>
        /// <param name="cancellationToken">要求をキャンセルするためのトークン</param>
        /// <returns>シリアル化された <see cref="DebugStatusDto"/> を含む HTTP 応答</returns>
        public Task<DebugHttpResponse> GetStatusAsync(CancellationToken cancellationToken = default) =>
            SendAsync(HttpMethod.Get, DebugHttpRoutes.Health, null, cancellationToken);

        /// <summary>
        /// 登録済みシグナルノードの取得（任意で種別、プレフィックス、有効状態による絞り込み）
        /// </summary>
        /// <param name="kind">任意のノード種別フィルター</param>
        /// <param name="prefix">任意のノード識別子プレフィックスフィルター</param>
        /// <param name="enabledOnly">有効なノードのみを含めるかどうか</param>
        /// <param name="cancellationToken">要求をキャンセルするためのトークン</param>
        /// <returns>シリアル化された <see cref="SignalNodesResponseDto"/> を含む HTTP 応答</returns>
        public Task<DebugHttpResponse> GetNodesAsync(
            string? kind = null,
            string? prefix = null,
            bool enabledOnly = false,
            CancellationToken cancellationToken = default
        )
        {
            var hasKind = !string.IsNullOrWhiteSpace(kind);
            var hasPrefix = !string.IsNullOrWhiteSpace(prefix);
            if (!hasKind && !hasPrefix && !enabledOnly)
            {
                return SendAsync(HttpMethod.Get, DebugHttpRoutes.SignalNodes, null, cancellationToken);
            }

            var queryParts = new List<string>(3);
            if (hasKind)
            {
                queryParts.Add("kind=" + Uri.EscapeDataString(kind!));
            }

            if (hasPrefix)
            {
                queryParts.Add("prefix=" + Uri.EscapeDataString(prefix!));
            }

            if (enabledOnly)
            {
                queryParts.Add("enabledOnly=true");
            }

            var path = DebugHttpRoutes.SignalNodes + "?" + string.Join("&", queryParts);
            return SendAsync(HttpMethod.Get, path, null, cancellationToken);
        }

        /// <summary>
        /// 識別子による単一シグナルノードの取得
        /// </summary>
        /// <param name="nodeId">ノード識別子</param>
        /// <param name="cancellationToken">要求をキャンセルするためのトークン</param>
        /// <returns>シリアル化された <see cref="SignalNodeDto"/> を含む HTTP 応答</returns>
        public Task<DebugHttpResponse> GetNodeAsync(string nodeId, CancellationToken cancellationToken = default) =>
            SendAsync(HttpMethod.Get, DebugHttpRoutes.SignalNodeById(nodeId), null, cancellationToken);

        /// <summary>
        /// ホストからの完全な状態スナップショットの取得
        /// </summary>
        /// <param name="cancellationToken">要求をキャンセルするためのトークン</param>
        /// <returns>シリアル化された <see cref="SignalSnapshotResponseDto"/> を含む HTTP 応答</returns>
        public Task<DebugHttpResponse> GetSnapshotAsync(CancellationToken cancellationToken = default) =>
            SendAsync(HttpMethod.Get, DebugHttpRoutes.SignalSnapshot, null, cancellationToken);

        /// <summary>
        /// 以前に送信されたコマンドの状態の照会
        /// </summary>
        /// <param name="commandId">コマンド識別子</param>
        /// <param name="cancellationToken">要求をキャンセルするためのトークン</param>
        /// <returns>シリアル化された <see cref="SignalCommandResponseDto"/> を含む HTTP 応答</returns>
        public Task<DebugHttpResponse> GetCommandAsync(
            string commandId,
            CancellationToken cancellationToken = default
        ) => SendAsync(HttpMethod.Get, DebugHttpRoutes.SignalCommandById(commandId), null, cancellationToken);

        /// <summary>
        /// 保留中コマンドのキャンセル要求
        /// </summary>
        /// <param name="commandId">コマンド識別子</param>
        /// <param name="cancellationToken">要求をキャンセルするためのトークン</param>
        /// <returns>シリアル化された <see cref="SignalCancelCommandResponseDto"/> を含む HTTP 応答</returns>
        public Task<DebugHttpResponse> CancelCommandAsync(
            string commandId,
            CancellationToken cancellationToken = default
        ) => SendAsync(HttpMethod.Post, DebugHttpRoutes.CancelSignalCommandById(commandId), "{}", cancellationToken);

        /// <summary>
        /// ホストへのシグナルコマンドの送信
        /// </summary>
        /// <param name="request">コマンド要求ペイロード</param>
        /// <param name="cancellationToken">要求をキャンセルするためのトークン</param>
        /// <returns>シリアル化された <see cref="SignalCommandResponseDto"/> を含む HTTP 応答</returns>
        public Task<DebugHttpResponse> SendCommandAsync(
            SignalCommandRequestDto request,
            CancellationToken cancellationToken = default
        )
        {
#if NET6_0_OR_GREATER
            ArgumentNullException.ThrowIfNull(request);
#else
            if (request is null)
            {
                throw new ArgumentNullException(nameof(request));
            }
#endif

            return SendJsonAsync(HttpMethod.Post, DebugHttpRoutes.SignalCommands, request, cancellationToken);
        }

        /// <summary>
        /// シグナルノードが指定された条件を満たすまでの待機
        /// </summary>
        /// <param name="request">待機要求ペイロード</param>
        /// <param name="cancellationToken">要求をキャンセルするためのトークン</param>
        /// <returns>シリアル化された <see cref="SignalWaitResponseDto"/> を含む HTTP 応答</returns>
        public Task<DebugHttpResponse> WaitForNodeAsync(
            SignalWaitRequestDto request,
            CancellationToken cancellationToken = default
        )
        {
#if NET6_0_OR_GREATER
            ArgumentNullException.ThrowIfNull(request);
#else
            if (request is null)
            {
                throw new ArgumentNullException(nameof(request));
            }
#endif

            return SendJsonAsync(HttpMethod.Post, DebugHttpRoutes.SignalWait, request, cancellationToken);
        }

        /// <summary>
        /// ホスト上でのコマンド記録の開始
        /// </summary>
        /// <param name="recordingId">任意の明示的な記録識別子</param>
        /// <param name="cancellationToken">要求をキャンセルするためのトークン</param>
        /// <returns>シリアル化された <see cref="SignalRecordingResponseDto"/> を含む HTTP 応答</returns>
        public Task<DebugHttpResponse> StartRecordingAsync(
            string? recordingId = null,
            CancellationToken cancellationToken = default
        ) =>
            SendJsonAsync(
                HttpMethod.Post,
                DebugHttpRoutes.SignalRecordingStart,
                new SignalRecordingStartRequestDto { RecordingId = recordingId },
                cancellationToken
            );

        /// <summary>
        /// ホスト上のアクティブなコマンド記録の停止
        /// </summary>
        /// <param name="cancellationToken">要求をキャンセルするためのトークン</param>
        /// <returns>シリアル化された <see cref="SignalRecordingResponseDto"/> を含む HTTP 応答</returns>
        public Task<DebugHttpResponse> StopRecordingAsync(CancellationToken cancellationToken = default) =>
            SendAsync(HttpMethod.Post, DebugHttpRoutes.SignalRecordingStop, "{}", cancellationToken);

        /// <summary>
        /// ホスト上に保存された全ての記録識別子の一覧
        /// </summary>
        /// <param name="cancellationToken">要求をキャンセルするためのトークン</param>
        /// <returns>シリアル化された <see cref="SignalRecordingsResponseDto"/> を含む HTTP 応答</returns>
        public Task<DebugHttpResponse> GetRecordingsAsync(CancellationToken cancellationToken = default) =>
            SendAsync(HttpMethod.Get, DebugHttpRoutes.SignalRecordings, null, cancellationToken);

        /// <summary>
        /// サーバー上の保存済み記録の再生と結果の状態の比較
        /// </summary>
        /// <param name="recordingId">再生する任意の記録識別子</param>
        /// <param name="cancellationToken">要求をキャンセルするためのトークン</param>
        /// <returns>シリアル化された <see cref="SignalReplayResponseDto"/> を含む HTTP 応答</returns>
        public Task<DebugHttpResponse> ReplayAsync(
            string? recordingId = null,
            CancellationToken cancellationToken = default
        ) =>
            SendJsonAsync(
                HttpMethod.Post,
                DebugHttpRoutes.SignalReplay,
                new SignalReplayRequestDto { RecordingId = recordingId },
                cancellationToken
            );

        /// <summary>
        /// <paramref name="payload"/> の JSON へのシリアル化と認証付き HTTP 要求の送信
        /// </summary>
        /// <typeparam name="T">シリアル化するペイロードの型</typeparam>
        /// <param name="method">HTTP メソッド</param>
        /// <param name="path">相対要求パス</param>
        /// <param name="payload">JSON としてシリアル化するペイロードオブジェクト</param>
        /// <param name="cancellationToken">要求をキャンセルするためのトークン</param>
        /// <returns>サーバーが返した HTTP 応答</returns>
        public Task<DebugHttpResponse> SendJsonAsync<T>(
            HttpMethod method,
            string path,
            T payload,
            CancellationToken cancellationToken = default
        )
        {
#if NET6_0_OR_GREATER
            ArgumentNullException.ThrowIfNull(method);
#else
            if (method is null)
            {
                throw new ArgumentNullException(nameof(method));
            }
#endif

            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("Path must not be empty.", nameof(path));
            }

            var json = JsonSerializer.Serialize(payload, DebugHttpJson.Options);
            return SendAsync(method, path, json, cancellationToken);
        }

        /// <summary>
        /// 任意の生 JSON 本文を伴う認証付き HTTP 要求の送信
        /// </summary>
        /// <param name="method">HTTP メソッド</param>
        /// <param name="path">相対要求パス</param>
        /// <param name="jsonBody">任意の生 JSON 要求本文</param>
        /// <param name="cancellationToken">要求をキャンセルするためのトークン</param>
        /// <returns>サーバーが返した HTTP 応答</returns>
        public async Task<DebugHttpResponse> SendAsync(
            HttpMethod method,
            string path,
            string? jsonBody = null,
            CancellationToken cancellationToken = default
        )
        {
#if NET6_0_OR_GREATER
            ArgumentNullException.ThrowIfNull(method);
#else
            if (method is null)
            {
                throw new ArgumentNullException(nameof(method));
            }
#endif

            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("Path must not be empty.", nameof(path));
            }

            using var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = _authorizationHeader;
            if (jsonBody is not null)
            {
                request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
            }

            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
#if NET5_0_OR_GREATER
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
#else
            var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
#endif
            return new DebugHttpResponse(response.StatusCode, body);
        }

        public Task<DebugHttpResponse> GetDebugSnapshotAsync(
            string? section = null,
            CancellationToken cancellationToken = default
        )
        {
            var route = string.IsNullOrWhiteSpace(section)
                ? DebugHttpRoutes.DebugSnapshot
                : DebugHttpRoutes.DebugSnapshot + "?section=" + Uri.EscapeDataString(section);
            return SendAsync(HttpMethod.Get, route, jsonBody: null, cancellationToken);
        }

        public Task<DebugHttpResponse> GetDebugSectionsAsync(CancellationToken cancellationToken = default) =>
            SendAsync(HttpMethod.Get, DebugHttpRoutes.DebugSections, jsonBody: null, cancellationToken);

        public Task<DebugHttpResponse> GetDebugSectionAsync(
            string sectionName,
            CancellationToken cancellationToken = default
        ) =>
            SendAsync(
                HttpMethod.Get,
                DebugHttpRoutes.DebugSectionByName(sectionName),
                jsonBody: null,
                cancellationToken
            );

        public Task<DebugHttpResponse> GetDebugControlsAsync(CancellationToken cancellationToken = default) =>
            SendAsync(HttpMethod.Get, DebugHttpRoutes.DebugControls, jsonBody: null, cancellationToken);

        public Task<DebugHttpResponse> InvokeDebugControlAsync(
            string controlId,
            CancellationToken cancellationToken = default
        ) =>
            SendAsync(
                HttpMethod.Post,
                DebugHttpRoutes.DebugControlInvoke(controlId),
                jsonBody: null,
                cancellationToken
            );

        public Task<DebugHttpResponse> SetDebugControlValueAsync(
            string controlId,
            JsonElement value,
            CancellationToken cancellationToken = default
        )
        {
            var json = JsonSerializer.Serialize(new { value }, DebugHttpJson.Options);
            return SendAsync(HttpMethod.Post, DebugHttpRoutes.DebugControlValue(controlId), json, cancellationToken);
        }

        /// <summary>
        /// このクライアントが所有するリソースの解放
        /// </summary>
        public void Dispose()
        {
            if (_ownsHttpClient)
            {
                _httpClient.Dispose();
            }
        }
    }
}
