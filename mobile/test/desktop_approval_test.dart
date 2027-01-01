import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';
import 'package:crypto/crypto.dart';
// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:mckuro_companion/screens/desktop_approval_screen.dart';
import 'package:mckuro_companion/services/desktop_approval.dart';
import 'package:mckuro_companion/services/kuro_login.dart';
import 'package:mobile_scanner/mobile_scanner.dart';

const session = KuroLoginSession(
  token: 'test-session',
  did: 'test-device',
  uid: '12345678',
  gameId: 3,
  roleName: '测试漂泊者',
);

class _Certificate extends Fake implements X509Certificate {
  @override
  final der = Uint8List.fromList([1, 2, 3]);
}

String code([Map<String, Object?> overrides = const {}]) => jsonEncode({
  'v': 1,
  'type': 'mckuro-login',
  'host': '192.168.1.5',
  'port': 12562,
  'cert': sha256.convert(_Certificate().der).toString(),
  'nonce': 'ab' * 32,
  'gameId': 3,
  'name': '工作电脑',
  'expires': DateTime.now().millisecondsSinceEpoch ~/ 1000 + 120,
  ...overrides,
});

class _Headers extends Fake implements HttpHeaders {
  @override
  ContentType? contentType;
}

class _Response extends Fake implements HttpClientResponse {
  _Response(this.statusCode);
  @override
  final int statusCode;
}

class _Request extends Fake implements HttpClientRequest {
  @override
  bool followRedirects = true;
  @override
  final headers = _Headers();
  @override
  late int contentLength;
  final body = <int>[];
  int status = 204;
  @override
  void add(List<int> data) => body.addAll(data);
  @override
  Future<HttpClientResponse> close() async => _Response(status);
}

class _Client extends Fake implements HttpClient {
  final request = _Request();
  int attempts = 0;
  bool skipCallback = false;
  @override
  Duration? connectionTimeout;
  @override
  String Function(Uri)? findProxy;
  @override
  bool Function(X509Certificate, String, int)? badCertificateCallback;

  @override
  Future<HttpClientRequest> postUrl(Uri url) async {
    attempts++;
    expect(url.toString(), 'https://192.168.1.5:12562/login');
    expect(findProxy!(url), 'DIRECT');
    expect(connectionTimeout, isNotNull);
    if (!skipCallback &&
        !badCertificateCallback!(_Certificate(), url.host, url.port)) {
      throw const HandshakeException();
    }
    return request;
  }

  @override
  void close({bool force = false}) => expect(force, isTrue);
}

class _Camera extends MobileScannerPlatform {
  bool denied = true;
  @override
  Stream<BarcodeCapture> get barcodesStream => const Stream.empty();
  @override
  Stream<TorchState> get torchStateStream => const Stream.empty();
  @override
  Stream<double> get zoomScaleStateStream => const Stream.empty();
  @override
  Future<MobileScannerViewAttributes> start(StartOptions options) async {
    if (denied) {
      throw const MobileScannerException(
        errorCode: MobileScannerErrorCode.permissionDenied,
      );
    }
    return const MobileScannerViewAttributes(
      cameraDirection: CameraFacing.back,
      currentTorchMode: TorchState.off,
      size: Size(640, 480),
    );
  }

  @override
  Widget buildCameraView() => const SizedBox.expand();
  @override
  Future<void> stop() async {}
  @override
  Future<void> dispose() async {}
}

void main() {
  test('only the selected game and canonical private IPv4 are accepted', () {
    for (final ip in [
      '10.0.0.1',
      '172.16.0.1',
      '172.31.255.254',
      '192.168.0.1',
    ]) {
      expect(DesktopApproval.parse(code({'host': ip}), session).host, ip);
    }
    final now = DateTime.now().millisecondsSinceEpoch ~/ 1000;
    for (final input in [
      'broken',
      '[]',
      '{}',
      for (final host in [
        'localhost',
        '127.0.0.1',
        '0.0.0.0',
        '::1',
        '::ffff:10.1.1.1',
        '169.254.1.1',
        '8.8.8.8',
        '172.15.0.1',
        '172.32.0.1',
        '192.169.1.1',
        '10.0.0.1/path',
        '10.0.0.1@example.com',
        '10.0.0.1\u0000',
        '10.0.0.256',
        '010.0.0.1',
        '10.0.1',
      ])
        code({'host': host}),
      for (final field in [
        {'v': 2},
        {'v': 1.0},
        {'type': 'pair'},
        {'gameId': 2},
        {'gameId': '3'},
        {'expires': now},
        {'expires': now + 1510},
        {'expires': now * 1000},
        {'name': '  '},
        {'name': '电脑\n其他地址'},
        {'name': '\u202e反向'},
        {'port': '1000'},
        {'port': 0},
        {'port': 65536},
        {'cert': 'AB' * 32},
        {'cert': '1' * 63},
        {'nonce': null},
        {'nonce': 'z' * 64},
      ])
        code(field),
    ]) {
      expect(
        () => DesktopApproval.parse(input, session),
        throwsA(isA<DesktopApprovalException>()),
      );
    }
  });

  test(
    'a mismatched or missing certificate check prevents all writes',
    () async {
      final client = _Client();
      await HttpOverrides.runZoned(() async {
        for (final skip in [false, true]) {
          client.skipCallback = skip;
          final target = DesktopApproval.parse(
            code({'cert': '0' * 64}),
            session,
          );
          await expectLater(target.send(), throwsA(isA<HandshakeException>()));
          expect(client.request.body, isEmpty);
        }
      }, createHttpClient: (_) => client);
    },
  );

  test('only HTTP 204 succeeds and redirects are disabled', () async {
    for (final status in [200, 302, 403, 500]) {
      final client = _Client()..request.status = status;
      final result = HttpOverrides.runZoned(
        DesktopApproval.parse(code(), session).send,
        createHttpClient: (_) => client,
      );
      await expectLater(result, throwsA(isA<DesktopApprovalException>()));
      expect(client.request.followRedirects, isFalse);
    }
  });

  testWidgets(
    'small phone retries permission and scan, sends only after confirmation',
    (tester) async {
      tester.view.physicalSize = const Size(320, 480);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      final oldCamera = MobileScannerPlatform.instance;
      final camera = _Camera();
      MobileScannerPlatform.instance = camera;
      addTearDown(() => MobileScannerPlatform.instance = oldCamera);

      Future<void> tap(String label) async {
        await tester.ensureVisible(find.text(label));
        await tester.tap(find.text(label));
        await tester.pumpAndSettle();
      }

      Future<void> scan(String value) async {
        final scanner = tester.widget<MobileScanner>(
          find.byType(MobileScanner),
        );
        scanner.onDetect!(
          BarcodeCapture(
            barcodes: [Barcode(format: BarcodeFormat.qrCode, rawValue: value)],
          ),
        );
        await tester.pumpAndSettle();
      }

      var client = _Client();
      await HttpOverrides.runZoned(() async {
        await tester.pumpWidget(
          MaterialApp(
            home: Builder(
              builder: (context) => TextButton(
                onPressed: () => Navigator.push(
                  context,
                  MaterialPageRoute<void>(
                    builder: (_) =>
                        const DesktopApprovalScreen(session: session),
                  ),
                ),
                child: const Text('连接'),
              ),
            ),
          ),
        );
        await tap('连接');
        expect(find.textContaining('系统设置'), findsOneWidget);
        camera.denied = false;
        await tap('重新扫码');
        await scan('https://example.com');
        expect(find.text('未完成授权'), findsOneWidget);
        await tap('重新扫码');
        await scan(code());
        expect(find.text('工作电脑'), findsOneWidget);
        expect(find.text('192.168.1.5:12562'), findsOneWidget);
        expect(find.text('鸣潮 · 测试漂泊者'), findsOneWidget);
        expect(find.text('UID 12345678'), findsOneWidget);
        for (final secret in [session.token, session.did, 'ab' * 32]) {
          expect(find.textContaining(secret), findsNothing);
        }
        await tap('重新扫码');
        await scan(code({'cert': '0' * 64}));
        expect(client.attempts, 0);
        await tap('确认授权');
        expect(find.textContaining('无法验证电脑证书'), findsOneWidget);
        expect(client.request.body, isEmpty);
        await tap('重新扫码');
        await scan(code());
        client.request.status = 403;
        await tap('确认授权');
        expect(find.textContaining('拒绝了授权'), findsOneWidget);
        await tap('重新扫码');
        await scan(code());
        client = _Client();
        await tap('确认授权');
        expect(client.attempts, 1);
        expect(find.text('连接'), findsOneWidget);
        expect(client.request.headers.contentType, ContentType.json);
        expect(client.request.contentLength, client.request.body.length);
        expect(jsonDecode(utf8.decode(client.request.body)), {
          'nonce': 'ab' * 32,
          'token': session.token,
          'did': session.did,
          'uid': session.uid,
        });
      }, createHttpClient: (_) => client);
    },
  );
}
