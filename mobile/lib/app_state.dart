import 'package:flutter/foundation.dart';
import 'models/app_models.dart';
import 'services/advisor.dart';
import 'services/advisor_data.dart';
import 'services/companion_client.dart';
import 'services/local_store.dart';
import 'services/mcguide.dart';

class AppState extends ChangeNotifier {
  final LocalStore store;
  final CompanionClient companion;
  final Advisor advisor;
  final McGuide guides;
  AppState({
    LocalStore? store,
    CompanionClient? companion,
    Advisor? advisor,
    McGuide? guides,
  }) : store = store ?? LocalStore(),
       companion = companion ?? CompanionClient(),
       guides = guides ?? McGuide(),
       advisor = advisor ?? Advisor();
  bool initialized = false;
  bool busy = false;
  String? error;
  List<DiscoveredDevice> devices = [];
  PairedDesktop? _desktop;
  String? get desktopName => _desktop?.deviceName;
  bool get isPaired => _desktop != null;
  String? get connectionHost => _desktop?.host;
  int get connectionPort => _desktop?.port ?? 24680;
  Map<String, dynamic>? snapshot;
  DateTime? get syncedAt => snapshot == null
      ? null
      : DateTime.parse(snapshot!['generatedAt'] as String);
  String? selectedGameId;
  String? selectedAccountId;
  AppSettings settings = const AppSettings();
  final List<ChatMessage> messages = [];
  bool chatting = false;
  String? chatStatus;
  bool _closed = false;

  List<Map<String, dynamic>> get games =>
      snapshot == null ? [] : objectList(snapshot!['games']);
  Map<String, dynamic>? get selectedGame => _find(games, 'id', selectedGameId);
  List<Map<String, dynamic>> get accounts =>
      selectedGame == null ? [] : objectList(selectedGame!['accounts']);
  Map<String, dynamic>? get selectedAccount =>
      _find(accounts, 'key', selectedAccountId);
  bool get needsAccount => accounts.isNotEmpty && selectedAccount == null;
  String accountLabel(Map<String, dynamic> account) {
    final samePlayer = accounts
        .where(
          (a) =>
              a['serverId'] == account['serverId'] &&
              a['playerId'] == account['playerId'],
        )
        .toList();
    return [
      if (samePlayer.length > 1)
        '账号 ${samePlayer.indexWhere((a) => a['key'] == account['key']) + 1}',
      if (account['serverId'] case final String server) '区服 $server',
      'UID ${account['playerId']}',
      if (account['name'] case final String name when name.isNotEmpty) name,
    ].join(' · ');
  }

  List<Map<String, dynamic>> get roles {
    final block = selectedAccount?['roles'];
    return block is Map && block['data'] is List
        ? objectList(block['data'])
        : [];
  }

  Map<String, dynamic>? _find(
    List<Map<String, dynamic>> values,
    String key,
    String? id,
  ) {
    for (final entry in values) {
      if (entry[key] == id) return entry;
    }
    return null;
  }

  void _notify() {
    if (!_closed) notifyListeners();
  }

  void _selectAvailable({bool allowInitialSelection = true}) {
    if (selectedGame == null) {
      selectedGameId = games.isEmpty ? null : games.first['id'] as String;
    }
    if (selectedAccount == null) {
      selectedAccountId = allowInitialSelection && accounts.length == 1
          ? accounts.single['key'] as String
          : null;
    }
  }

  void selectGame(String id) {
    if (busy || chatting || id == selectedGameId) return;
    if (_find(games, 'id', id) == null) throw ArgumentError('未知游戏');
    selectedGameId = id;
    selectedAccountId = null;
    _selectAvailable();
    clearChat();
  }

  void selectAccount(String id) {
    if (busy || chatting || id == selectedAccountId) return;
    if (_find(accounts, 'key', id) == null) throw ArgumentError('未知账号');
    selectedAccountId = id;
    clearChat();
  }

  Future<void> _action(Future<void> Function() action) async {
    if (busy || chatting) return;
    busy = true;
    error = null;
    _notify();
    try {
      await action();
    } catch (e) {
      error = e.toString();
    } finally {
      busy = false;
      _notify();
    }
  }

  Future<void> initialize() => _action(() async {
    try {
      settings = await store.loadSettings();
      _desktop = await store.loadDesktop();
      final cached = _desktop == null ? null : await store.loadSnapshot();
      if (cached != null && cached['pairedDeviceId'] == _desktop!.deviceId) {
        _checkIdentities(cached);
        snapshot = cached;
      }
      _selectAvailable();
    } finally {
      initialized = true;
    }
  });
  Future<void> discover() => _action(() async {
    devices = await companion.discover();
  });
  Future<void> pair({
    required String host,
    required int port,
    required String code,
  }) => _action(() async {
    final desktop = await companion.pair(host.trim(), port, code.trim());
    // Clear previous account data before persisting a new device identity.
    await store.saveSnapshot(null);
    await store.saveDesktop(desktop);
    _desktop = desktop;
    snapshot = null;
    selectedAccountId = null;
    selectedGameId = null;
    messages.clear();
    await _sync();
  });
  Future<void> _sync() async {
    if (_desktop == null) throw StateError('请先配对桌面端');
    final fresh = await companion.sync(_desktop!);
    _checkIdentities(fresh);
    await store.saveSnapshot({...fresh, 'pairedDeviceId': _desktop!.deviceId});
    final firstSync = snapshot == null;
    snapshot = fresh;
    _selectAvailable(allowInitialSelection: firstSync);
    messages.clear();
  }

  void _checkIdentities(Map<String, dynamic> value) {
    final games = <String>{};
    final keys = <String>{};
    for (final game in objectList(value['games'])) {
      final id = game['id'] as String;
      if (!['waves', 'punish'].contains(id) || !games.add(id)) {
        throw const FormatException('游戏标识无效或重复');
      }
      for (final account in objectList(game['accounts'])) {
        final key = account['key'] as String;
        final parts = key.split(':').map(Uri.decodeComponent).toList();
        if (!keys.add(key) ||
            parts.length != (account['serverId'] == null ? 3 : 4) ||
            parts.any((part) => part.trim().isEmpty) ||
            parts.first != id ||
            parts.last != account['playerId'] ||
            (account['serverId'] != null && parts[2] != account['serverId'])) {
          throw const FormatException('账号、区服或角色标识冲突，已拒绝这份快照');
        }
        final roles = (account['roles'] as Map?)?['data'];
        if (roles is List) {
          final seen = <String>{};
          for (final role in objectList(roles)) {
            final roleId = role['id'] as String;
            final details = role['details'] as Map?;
            final bodyId = details?['body']?['bodyId'] ?? details?['bodyId'];
            if (roleId.isEmpty ||
                !seen.add(roleId) ||
                bodyId != null && '$bodyId' != roleId) {
              throw const FormatException('角色编号冲突，已拒绝这份快照');
            }
          }
        }
      }
    }
  }

  Future<void> sync() => _action(_sync);
  Future<void> disconnect() => _action(() async {
    await store.saveSnapshot(null);
    await store.saveDesktop(null);
    _desktop = null;
    snapshot = null;
    selectedGameId = null;
    selectedAccountId = null;
    messages.clear();
  });
  Future<void> saveSettings(AppSettings value) => _action(() async {
    if (value.baseUrl.isNotEmpty) Advisor.modelEndpoint(value.baseUrl);
    if (!['brave', 'tavily'].contains(value.searchProvider)) {
      throw const FormatException('不支持的搜索服务');
    }
    await store.saveSettings(value);
    settings = value;
    messages.clear();
  });
  void clearChat() {
    if (chatting) return;
    messages.clear();
    error = null;
    chatStatus = null;
    _notify();
  }

  void clearError() {
    error = null;
    _notify();
  }

  AdvisorContext _context(Map<String, dynamic>? selected) => AdvisorContext(
    gameId: selected == null ? null : selectedGameId,
    accounts: games.expand((game) => objectList(game['accounts'])),
    selected: selected,
    secrets: [
      settings.apiKey,
      settings.searchApiKey,
      if (_desktop case final desktop?) ...[
        desktop.token,
        desktop.deviceId,
        desktop.deviceName,
      ],
    ],
  );

  GuideFit compareGuide(GuidePlan plan) => GuideFit(
    plan,
    selectedGameId == 'waves' ? _context(selectedAccount).roles : const [],
  );

  Future<String> analyzeGuide(GuidePlan plan) => advisor.guideAdvice(
    settings: settings,
    context: _context(settings.shareAccountData ? selectedAccount : null),
    plan: plan,
  );

  Future<void> sendMessage(String text) async {
    if (chatting || busy || text.trim().isEmpty) return;
    if (settings.shareAccountData && needsAccount) {
      error = '请先在概览或角色页选择要分析的账号';
      _notify();
      return;
    }
    final context = _context(
      settings.shareAccountData ? selectedAccount : null,
    );
    if (context.blocks(text)) {
      error = '检测到账号标识、联系方式或凭据，请移除后再发送';
      _notify();
      return;
    }
    error = null;
    chatting = true;
    messages.add(ChatMessage(role: 'user', content: text.trim()));
    _notify();
    try {
      final answer = await advisor.reply(
        settings: settings,
        history: List.of(messages),
        context: context,
        onStatus: (value) {
          chatStatus = value;
          _notify();
        },
      );
      messages.add(ChatMessage(role: 'assistant', content: answer));
    } catch (e) {
      error = e.toString();
    } finally {
      chatting = false;
      chatStatus = null;
      _notify();
    }
  }

  @override
  void dispose() {
    _closed = true;
    companion.close();
    guides.close();
    advisor.close();
    super.dispose();
  }
}
