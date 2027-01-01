import 'dart:convert';
import 'dart:math';
import 'package:http/http.dart' as http;

final class KuroLoginSession {
  const KuroLoginSession({
    required this.token,
    required this.did,
    required this.uid,
    required this.gameId,
    required this.roleName,
  });

  final String token;
  final String did;
  // 游戏角色的 roleId，和库街区 userId 不同。
  final String uid;
  final int gameId;
  final String roleName;
}

typedef KuroBoundRole = ({KuroLoginSession session, String? server});

final class KuroLoginException implements Exception {
  const KuroLoginException(this.message);
  final String message;
}

/// 仅供一次手机登录操作使用。退出页面时销毁，不写入随行端同步或模型数据。
final class KuroLoginClient {
  KuroLoginClient({http.Client? client}) : _client = client ?? http.Client();

  static const captchaId = '3f7e2d848ce0cb7e7d019d621e556ce2';
  static final mobilePattern = RegExp(r'^1[3-9]\d{9}$');
  static const _timeout = Duration(seconds: 15);
  final http.Client _client;
  final String _did = _deviceId();
  String? _sentTo;
  String? _token;
  String? _userId;

  bool get codeSent => _sentTo != null;
  bool get loggedIn => _token != null;

  static String _deviceId() {
    final random = Random.secure();
    return List.generate(
      16,
      (_) => random.nextInt(256).toRadixString(16).padLeft(2, '0'),
    ).join();
  }

  static Map<String, dynamic> _decode(String source) {
    // FormatException 可能包含原始响应，不能将其传播到界面或日志。
    const invalid = KuroLoginException('验证数据格式有误，请重试');
    try {
      final json = jsonDecode(source);
      if (json is Map<String, dynamic>) return json;
    } on FormatException {
      throw invalid;
    }
    throw invalid;
  }

  Future<Map<String, dynamic>> _post(
    String path,
    Map<String, String> fields, {
    String? token,
  }) async {
    final request = http.Request('POST', Uri.https('api.kurobbs.com', path))
      ..followRedirects = false
      ..headers.addAll({
        'devCode': _did,
        'countryCode': 'CN',
        'source': 'android',
        'lang': 'zh-Hans',
        'version': '3.1.2',
        'User-Agent': 'okhttp/3.11.0',
        if (token == null) ...{
          'osVersion': 'Android',
          'distinct_id': 'e0f62c50-4c62-4983-9f6a-bf96f3566095',
          'model': '23127PN0CC',
          'channelId': '2',
        } else ...{
          'Accept': 'application/json, text/plain, */*',
          'versionCode': '30102',
          'channelId': '8',
          'token': token,
        },
      })
      ..bodyFields = fields;
    final response = await http.Response.fromStream(
      await _client.send(request).timeout(_timeout),
    ).timeout(_timeout);
    if (response.statusCode == 429) {
      throw const KuroLoginException('操作过于频繁，请稍后再试');
    }
    if (response.statusCode != 200) {
      throw const KuroLoginException('库街区服务暂时不可用，请稍后重试');
    }
    return _decode(utf8.decode(response.bodyBytes));
  }

  Future<void> sendSms(String mobile, String validation) async {
    if (!mobilePattern.hasMatch(mobile)) {
      throw const KuroLoginException('请输入正确的 11 位手机号');
    }
    final proof = _decode(validation);
    for (final key in [
      'lot_number',
      'captcha_output',
      'pass_token',
      'gen_time',
    ]) {
      final value = proof[key];
      if (key == 'gen_time' && value is int && value > 0) continue;
      if (value is! String || value.trim().isEmpty) {
        throw const KuroLoginException('请重新完成人机验证');
      }
    }
    proof['captcha_id'] = captchaId;
    final result = await _post('/user/getSmsCode', {
      'mobile': mobile,
      'geeTestData': jsonEncode(proof),
    });
    if (result['code'] == 242) {
      throw const KuroLoginException('验证码发送过于频繁，请稍后再试');
    }
    final data = result['data'];
    if (data is Map && data['geeTest'] == true) {
      throw const KuroLoginException('请重新完成人机验证');
    }
    if (result['success'] == false ||
        !(result['success'] == true ||
            result['code'] == 200 ||
            result['code'] == 0 ||
            data is Map && data['geeTest'] == false)) {
      throw const KuroLoginException('验证码发送失败，请稍后重试');
    }
    _sentTo = mobile;
  }

  void changeMobile() => _sentTo = null;

  Future<void> login(String code) async {
    final mobile = _sentTo;
    if (mobile == null) throw const KuroLoginException('请先获取短信验证码');
    if (!RegExp(r'^\d+$').hasMatch(code)) {
      throw const KuroLoginException('请输入短信验证码');
    }
    final result = await _post('/user/sdkLogin', {
      'mobile': mobile,
      'devCode': _did,
      'code': code,
    });
    final data = result['data'];
    if (result['success'] != true || data is! Map) {
      throw const KuroLoginException('登录失败，请检查短信验证码后重试');
    }
    final token = data['token'];
    final owner = _id(data['userId']);
    if (owner == null ||
        token is! String ||
        !RegExp(r'^[!-~]+$').hasMatch(token)) {
      throw const KuroLoginException('库街区登录信息不完整，请重新登录');
    }
    _sentTo = null;
    _token = token;
    _userId = owner;
  }

  static String? _id(Object? value) {
    if (value is! String && value is! int) return null;
    final id = value.toString();
    return RegExp(r'^0*[1-9]\d*$').hasMatch(id) ? id : null;
  }

  Future<List<KuroBoundRole>> roles(int gameId) async {
    final token = _token;
    if (token == null) throw const KuroLoginException('请先登录库街区');
    if (gameId != 2 && gameId != 3) throw ArgumentError.value(gameId);
    final result = await _post('/gamer/role/list', {
      'gameId': gameId.toString(),
    }, token: token);
    final items = result['data'];
    if (result['code'] != 200 || result['success'] == false || items is! List) {
      throw const KuroLoginException('无法获取角色，请重试');
    }
    return items.map<KuroBoundRole>((item) {
      if (item is! Map ||
          item['gameId'] != gameId ||
          _id(item['userId']) != _userId) {
        throw const KuroLoginException('角色与登录账号或游戏不匹配，请重新登录');
      }
      final uid = _id(item['roleId']);
      final name = item['roleName'];
      if (uid == null || name is! String || name.trim().isEmpty) {
        throw const KuroLoginException('角色信息不完整，请在库街区确认绑定');
      }
      final server = item['serverName'];
      return (
        session: KuroLoginSession(
          token: token,
          did: _did,
          uid: uid,
          gameId: gameId,
          roleName: name,
        ),
        server: server is String && server.trim().isNotEmpty
            ? server
            : _id(item['serverId']),
      );
    }).toList();
  }

  void close() {
    _sentTo = null;
    _token = null;
    _userId = null;
    _client.close();
  }
}
