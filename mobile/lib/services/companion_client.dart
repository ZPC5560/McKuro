import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'package:http/http.dart' as http;
import '../models/app_models.dart';

bool isLocalHost(String host) {
  if (host == 'localhost') return true;
  final ip = InternetAddress.tryParse(host);
  if (ip == null || ip.type != InternetAddressType.IPv4) return false;
  final b = ip.rawAddress;
  return b[0] == 10 ||
      b[0] == 127 ||
      (b[0] == 192 && b[1] == 168) ||
      (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
      (b[0] == 169 && b[1] == 254);
}

class CompanionClient {
  final http.Client client;
  CompanionClient({http.Client? client}) : client = client ?? http.Client();

  Future<List<DiscoveredDevice>> discover() async {
    final socket = await RawDatagramSocket.bind(InternetAddress.anyIPv4, 0);
    socket.broadcastEnabled = true;
    final found = <String, DiscoveredDevice>{};
    final subscription = socket.listen((event) {
      if (event != RawSocketEvent.read) return;
      for (
        var packet = socket.receive();
        packet != null;
        packet = socket.receive()
      ) {
        try {
          final json =
              jsonDecode(utf8.decode(packet.data)) as Map<String, dynamic>;
          if (json['protocolVersion'] != 1 ||
              json['deviceId'] is! String ||
              json['deviceName'] is! String ||
              json['port'] is! int ||
              !isLocalHost(packet.address.address)) {
            continue;
          }
          final port = json['port'] as int;
          if (port < 1 || port > 65535) continue;
          final device = DiscoveredDevice(
            deviceId: json['deviceId'] as String,
            deviceName: json['deviceName'] as String,
            host: packet.address.address,
            port: port,
          );
          found[device.deviceId] = device;
        } on FormatException {
          /* Ignore unrelated LAN datagrams. */
        } on TypeError {
          /* Ignore malformed discovery advertisements. */
        }
      }
    });
    try {
      for (var i = 0; i < 3; i++) {
        socket.send(
          utf8.encode('MCKURO_DISCOVER_V1'),
          InternetAddress('255.255.255.255'),
          24681,
        );
        await Future<void>.delayed(const Duration(seconds: 1));
      }
      return found.values.toList();
    } finally {
      await subscription.cancel();
      socket.close();
    }
  }

  Uri _uri(String host, int port, String path) {
    if (!isLocalHost(host) || port < 1 || port > 65535) {
      throw const FormatException('请输入局域网 IPv4 地址和有效端口');
    }
    return Uri(scheme: 'http', host: host, port: port, path: path);
  }

  Future<Map<String, dynamic>> _read(http.Request request) async {
    request.followRedirects = false;
    final response = await http.Response.fromStream(
      await client.send(request).timeout(const Duration(seconds: 15)),
    ).timeout(const Duration(seconds: 20));
    if (response.statusCode == 401 || response.statusCode == 403) {
      throw const HttpException('配对码无效或设备授权已撤销，请重新配对');
    }
    if (response.statusCode == 429) throw const HttpException('配对尝试过于频繁，请稍后重试');
    if (response.statusCode != 200) {
      throw HttpException('桌面服务返回 HTTP ${response.statusCode}');
    }
    return jsonDecode(utf8.decode(response.bodyBytes)) as Map<String, dynamic>;
  }

  Future<PairedDesktop> pair(String host, int port, String code) async {
    if (!RegExp(r'^\d{6}$').hasMatch(code)) {
      throw const FormatException('请输入桌面端显示的六位配对码');
    }
    final request = http.Request('POST', _uri(host, port, '/api/v1/pair'))
      ..headers['Content-Type'] = 'application/json'
      ..body = jsonEncode({'code': code, 'deviceName': 'McKuro Android'});
    final data = await _read(request);
    return PairedDesktop(
      deviceId: data['deviceId'] as String,
      deviceName: data['deviceName'] as String,
      host: host,
      port: port,
      token: data['token'] as String,
    );
  }

  Future<Map<String, dynamic>> sync(PairedDesktop desktop) async {
    final request = http.Request(
      'GET',
      _uri(desktop.host, desktop.port, '/api/v1/snapshot'),
    )..headers['Authorization'] = 'Bearer ${desktop.token}';
    final result = await _read(request);
    if (result['schemaVersion'] != 1 ||
        result['games'] is! List ||
        result['generatedAt'] is! String) {
      throw const FormatException('桌面数据格式不兼容，请更新两端软件');
    }
    return result;
  }

  void close() => client.close();
}
