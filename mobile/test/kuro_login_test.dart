import 'dart:convert';
// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:mckuro_companion/screens/kuro_login_screen.dart';
import 'package:mckuro_companion/services/kuro_login.dart';

const _phone = '13000000000';
const _sms = '000008';
const _proof = {
  'lot_number': 'example-lot',
  'captcha_output': '+test&fixture=',
  'pass_token': 'mock-proof',
  'gen_time': '1234567890',
};
const _login = {
  'success': true,
  'data': {'userId': '42', 'token': 'fixture-only'},
};
const _role = {
  'gameId': 2,
  'userId': 42,
  'roleId': '0012',
  'roleName': '指挥官',
  'serverName': '测试服',
};

http.Response _json(Object data) =>
    http.Response.bytes(utf8.encode(jsonEncode(data)), 200);

void main() {
  late KuroLoginClient client;
  late List<http.Request> requests;
  late List<http.Response> replies;
  final rejected = throwsA(isA<KuroLoginException>());

  setUp(() {
    requests = [];
    replies = [];
    client = KuroLoginClient(
      client: MockClient((request) async {
        requests.add(request);
        expect(request.method, 'POST');
        expect(request.url.origin, 'https://api.kurobbs.com');
        expect(request.url.hasQuery, isFalse);
        expect(request.followRedirects, isFalse);
        return replies.removeAt(0);
      }),
    );
  });

  tearDown(() => client.close());

  testWidgets('320×568 窄屏可查看手机号错误提示，重新进入后不保留输入', (tester) async {
    tester.view.physicalSize = const Size(320, 568);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);
    const app = MaterialApp(home: KuroLoginScreen());
    await tester.pumpWidget(app);
    await tester.enterText(find.byType(TextField), '123');
    await tester.tap(find.text('获取短信验证码'));
    await tester.pumpAndSettle();
    final error = find.text('请输入正确的 11 位手机号');
    expect(error, findsOneWidget);
    await tester.ensureVisible(error);
    await tester.pumpAndSettle();
    expect(tester.getRect(error).bottom, lessThanOrEqualTo(568));
    expect(find.text('短信验证码'), findsNothing);
    expect(tester.takeException(), isNull);
    await tester.pumpWidget(const SizedBox.shrink());
    await tester.pumpWidget(app);
    expect(
      tester.widget<TextField>(find.byType(TextField)).controller!.text,
      isEmpty,
    );
    expect(error, findsNothing);
  });

  Future<void> signIn() async {
    replies.addAll([
      _json({
        'data': {'geeTest': false},
      }),
      _json(_login),
    ]);
    await client.sendSms(_phone, jsonEncode(_proof));
    await client.login(_sms);
  }

  test('设备标识贯穿发码、登录、选角，手机号和短信码不进入选角请求', () async {
    await signIn();
    expect(client.loggedIn, isTrue);
    expect(client.codeSent, isFalse);
    replies.add(
      _json({
        'code': 200,
        'data': [
          _role,
          {..._role, 'serverName': '另一区'},
        ],
      }),
    );
    final roles = await client.roles(2);
    expect(roles.map((r) => r.server), ['测试服', '另一区']);
    final session = roles.first.session;
    expect(session.uid, '0012');
    expect(session.roleName, '指挥官');
    expect(session.gameId, 2);
    expect(session.did, matches(RegExp(r'^[0-9a-f]{32}$')));
    expect(session.toString(), isNot(contains('fixture-only')));
    expect(requests.map((r) => r.url.path), [
      '/user/getSmsCode',
      '/user/sdkLogin',
      '/gamer/role/list',
    ]);
    for (final request in requests) {
      expect(request.headers['devCode'], session.did);
    }
    expect(requests.first.bodyFields['mobile'], _phone);
    expect(jsonDecode(requests.first.bodyFields['geeTestData']!), {
      ..._proof,
      'captcha_id': KuroLoginClient.captchaId,
    });
    expect(requests[1].bodyFields, {
      'mobile': _phone,
      'code': _sms,
      'devCode': session.did,
    });
    expect(
      requests.take(2).any((r) => r.headers.containsKey('token')),
      isFalse,
    );
    expect(requests.last.headers['token'], 'fixture-only');
    expect(requests.last.bodyFields, {'gameId': '2'});
  });

  test('缺少有效手机号、极验结果或发码记录时不发请求', () async {
    await expectLater(client.sendSms('123', jsonEncode(_proof)), rejected);
    await expectLater(client.sendSms(_phone, '{}'), rejected);
    await expectLater(client.sendSms(_phone, 'invalid-json'), rejected);
    await expectLater(client.login(_sms), rejected);
    await expectLater(client.roles(3), rejected);
    expect(requests, isEmpty);
  });

  test('拦截限流、再次验证要求、重定向和不合规的服务响应', () async {
    for (final reply in [
      _json({'code': 242, 'success': true}),
      _json({
        'code': 200,
        'data': {'geeTest': true},
      }),
      _json({'success': false, 'msg': 'fixture-only'}),
      http.Response('fixture-only', 200),
      http.Response('', 302),
      http.Response('', 429),
    ]) {
      replies.add(reply);
      await expectLater(
        client.sendSms(_phone, jsonEncode(_proof)),
        throwsA(
          isA<KuroLoginException>().having(
            (e) => e.message,
            '提示',
            isNot(contains('fixture-only')),
          ),
        ),
      );
      expect(client.codeSent, isFalse);
    }
  });

  test('更换手机号后旧验证码不可继续登录', () async {
    replies.add(_json({'code': 200}));
    await client.sendSms(_phone, jsonEncode(_proof));
    client.changeMobile();
    await expectLater(client.login(_sms), rejected);
    expect(requests, hasLength(1));
  });

  test('拒绝错误短信和缺失身份字段的响应', () async {
    replies.addAll([
      _json({'success': true}),
      _json({'success': false, 'data': _login['data']}),
      _json({
        'success': true,
        'data': {'userId': '42'},
      }),
      _json({
        'success': true,
        'data': {'token': 'fixture-only'},
      }),
    ]);
    await client.sendSms(_phone, jsonEncode(_proof));
    await expectLater(client.login(''), rejected);
    for (var i = 0; i < 3; i++) {
      await expectLater(client.login(_sms), rejected);
      expect(client.loggedIn, isFalse);
    }
  });

  test('鸣潮支持数字角色 ID，空绑定返回空列表', () async {
    await signIn();
    replies.addAll([
      _json({'code': 200, 'data': []}),
      _json({
        'code': 200,
        'data': [
          {..._role, 'gameId': 3, 'roleId': 111},
        ],
      }),
    ]);
    expect(await client.roles(3), isEmpty);
    expect((await client.roles(3)).single.session.uid, '111');
    expect(requests.last.bodyFields, {'gameId': '3'});
  });

  test('同一列表混入他人角色、其他游戏或缺失字段时拒绝整批', () async {
    await signIn();
    for (final invalid in [
      {..._role, 'userId': 43},
      {..._role, 'gameId': 3},
      {..._role, 'roleId': ''},
      {..._role, 'roleName': null},
    ]) {
      replies.add(
        _json({
          'code': 200,
          'data': [_role, invalid],
        }),
      );
      await expectLater(client.roles(2), rejected);
    }
  });
}
