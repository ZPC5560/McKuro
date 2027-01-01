import 'dart:convert';
import 'dart:io';
import 'package:crypto/crypto.dart';
import 'kuro_login.dart';

final class DesktopApprovalException implements Exception {
  const DesktopApprovalException(this.message);
  final String message;
}

final class DesktopApproval {
  DesktopApproval._(
    this.name,
    this.host,
    this.port,
    this._cert,
    this._nonce,
    this._expires,
    this._session,
  );

  final String name;
  final String host;
  final int port;
  final String _cert;
  final String _nonce;
  final int _expires;
  final KuroLoginSession _session;

  static final _hex = RegExp(r'^[0-9a-f]{64}$');
  static final _unsafeName = RegExp(
    r'[\x00-\x1f\x7f-\x9f\u200b-\u200f\u2028-\u202e\u2066-\u2069]',
  );

  static bool _privateIPv4(String host) {
    final ip = InternetAddress.tryParse(host);
    if (ip == null || ip.type != InternetAddressType.IPv4) return false;
    final bytes = ip.rawAddress;
    return host == bytes.join('.') &&
        (bytes[0] == 10 ||
            (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) ||
            (bytes[0] == 192 && bytes[1] == 168));
  }

  factory DesktopApproval.parse(String source, KuroLoginSession session) {
    const invalid = DesktopApprovalException('请扫描本人电脑上 McKuro 生成的随行端授权码');
    final Object? data;
    try {
      data = jsonDecode(source);
    } on FormatException {
      // FormatException 包含原始二维码内容。
      throw invalid;
    }
    if (data
        case {
          'type': 'mckuro-login',
          'v': int version,
          'host': String host,
          'port': int port,
          'name': String name,
          'cert': String cert,
          'nonce': String nonce,
          'gameId': int gameId,
          'expires': int expires,
        }
        when version == 1 &&
            (gameId == 2 || gameId == 3) &&
            _privateIPv4(host) &&
            port > 0 &&
            port <= 65535 &&
            name.trim().isNotEmpty &&
            name.length <= 64 &&
            !_unsafeName.hasMatch(name) &&
            _hex.hasMatch(cert) &&
            _hex.hasMatch(nonce)) {
      if (gameId != session.gameId) {
        throw const DesktopApprovalException('游戏不匹配，请在电脑上切换到相同游戏并重新生成授权码');
      }
      return DesktopApproval._(name, host, port, cert, nonce, expires, session)
        .._checkExpiry();
    }
    throw invalid;
  }

  void _checkExpiry() {
    final remaining = _expires - DateTime.now().millisecondsSinceEpoch ~/ 1000;
    if (remaining <= 0 || remaining > 150) {
      throw const DesktopApprovalException('授权码已过期或两端时间不一致，请核对时间并重新生成');
    }
  }

  Future<void> send() async {
    _checkExpiry();
    final body = utf8.encode(
      jsonEncode({
        'nonce': _nonce,
        'token': _session.token,
        'did': _session.did,
        'uid': _session.uid,
      }),
    );
    if (body.length > 8192) {
      throw const DesktopApprovalException('登录数据过长，请返回并重新登录');
    }
    const timeout = Duration(seconds: 10);
    var verified = false;
    final client = HttpClient(context: SecurityContext(withTrustedRoots: false))
      ..connectionTimeout = timeout
      ..findProxy = ((_) => 'DIRECT')
      ..badCertificateCallback = (certificate, peer, peerPort) {
        verified =
            peer == host &&
            peerPort == port &&
            sha256.convert(certificate.der).toString() == _cert;
        return verified;
      };
    try {
      final uri = Uri(scheme: 'https', host: host, port: port, path: '/login');
      final request = await client.postUrl(uri).timeout(timeout);
      // 即便平台未调用证书回调，也不能发送凭据。
      if (!verified) throw const HandshakeException();
      _checkExpiry();
      request
        ..followRedirects = false
        ..headers.contentType = ContentType.json
        ..contentLength = body.length
        ..add(body);
      final response = await request.close().timeout(timeout);
      if (response.statusCode == HttpStatus.forbidden) {
        throw const DesktopApprovalException('电脑拒绝了授权，请核对账号并重新生成授权码');
      }
      if (response.statusCode != HttpStatus.noContent) {
        throw const DesktopApprovalException('电脑未确认授权，请查看电脑端的提示');
      }
    } finally {
      client.close(force: true);
    }
  }
}
