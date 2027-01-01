class AppSettings {
  final String baseUrl;
  final String apiKey;
  final String model;
  final String searchProvider;
  final String searchApiKey;
  final bool shareAccountData;

  const AppSettings({
    this.baseUrl = '',
    this.apiKey = '',
    this.model = '',
    this.searchProvider = 'brave',
    this.searchApiKey = '',
    this.shareAccountData = false,
  });

  factory AppSettings.fromJson(Map<String, dynamic> json) => AppSettings(
    baseUrl: json['baseUrl'] as String,
    apiKey: json['apiKey'] as String,
    model: json['model'] as String,
    searchProvider: json['searchProvider'] as String,
    searchApiKey: json['searchApiKey'] as String,
    shareAccountData: json['shareAccountData'] as bool,
  );

  Map<String, dynamic> toJson() => {
    'baseUrl': baseUrl,
    'apiKey': apiKey,
    'model': model,
    'searchProvider': searchProvider,
    'searchApiKey': searchApiKey,
    'shareAccountData': shareAccountData,
  };
}

class DiscoveredDevice {
  final String deviceId;
  final String deviceName;
  final String host;
  final int port;
  const DiscoveredDevice({
    required this.deviceId,
    required this.deviceName,
    required this.host,
    required this.port,
  });
}

class PairedDesktop {
  final String deviceId;
  final String deviceName;
  final String host;
  final int port;
  final String token;
  const PairedDesktop({
    required this.deviceId,
    required this.deviceName,
    required this.host,
    required this.port,
    required this.token,
  });
  factory PairedDesktop.fromJson(Map<String, dynamic> j) => PairedDesktop(
    deviceId: j['deviceId'] as String,
    deviceName: j['deviceName'] as String,
    host: j['host'] as String,
    port: j['port'] as int,
    token: j['token'] as String,
  );
  Map<String, dynamic> toJson() => {
    'deviceId': deviceId,
    'deviceName': deviceName,
    'host': host,
    'port': port,
    'token': token,
  };
}

class ChatMessage {
  final String role;
  final String content;
  const ChatMessage({required this.role, required this.content});
}

List<Map<String, dynamic>> objectList(dynamic value) => (value as List)
    .map((entry) => Map<String, dynamic>.from(entry as Map))
    .toList();
