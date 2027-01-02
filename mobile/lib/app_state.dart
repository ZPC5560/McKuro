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
  /// 同一角色在旧版快照里可能被拆成多个 UID 相同但数据分区的条目：
  /// 当前选中项存在唯一库街区账号且其它条目是本地启动器/未关联别名时，
  /// 把同一角色下的各分区合并展示。多个库街区账号或多个区服保持隔离。
  Map<String, dynamic>? get effectiveAccount {
    final selected = selectedAccount;
    if (selected == null) return null;
    return effectiveAccountFor(selected);
  }

  /// Returns the display projection for one account, merging safe local
  /// aliases of the same Waves player when applicable.
  Map<String, dynamic> effectiveAccountFor(Map<String, dynamic> account) {
    if (selectedGameId != 'waves') return account;
    final samePlayer = _mergeableWavesAccounts(account);
    if (samePlayer.length <= 1) return account;
    final merged = Map<String, dynamic>.from(account);
    for (final section in const [
      'roles',
      'daily',
      'challenges',
      'gacha',
      'playTime',
    ]) {
      if (!_hasSection(merged[section])) {
        for (final other in samePlayer) {
          if (_hasSection(other[section])) {
            merged[section] = other[section];
            break;
          }
        }
      }
    }
    for (final entry in samePlayer) {
      final entryName = entry['name'];
      final currentName = merged['name'];
      if ((currentName == null ||
              currentName == '本地记录（未关联账号）' ||
              currentName == '') &&
          entryName is String &&
          entryName.isNotEmpty &&
          entryName != '本地记录（未关联账号）') {
        merged['name'] = entryName;
      }
    }
    for (final field in const ['name', 'serverId']) {
      if (merged[field] == null) {
        for (final other in samePlayer) {
          if (other[field] != null) {
            merged[field] = other[field];
            break;
          }
        }
      }
    }
    return merged;
  }

  List<String>? _keyParts(String key) {
    try {
      return key.split(':').map(Uri.decodeComponent).toList();
    } on ArgumentError {
      return null;
    } on FormatException {
      return null;
    }
  }

  /// 桌面端为鸣潮库街区账号生成 `waves:<库街区账号>:<角色UID>` 三段 key；
  /// 归并本地每日数据后附加的 serverId 只是展示元数据，不进入 key。
  bool _isWavesLibraryKey(List<String> parts) {
    if (parts.length != 3) return false;
    final owner = parts[1];
    return owner.isNotEmpty &&
        owner != 'player' &&
        owner != 'legacy' &&
        owner != 'local' &&
        !owner.startsWith('local:');
  }

  bool _isWavesAlias(Map<String, dynamic> account) {
    final key = account['key'];
    if (key is! String) return false;
    final parts = _keyParts(key);
    if (parts == null || parts.length < 3 || parts.first != 'waves') {
      return false;
    }
    final owner = parts[1];
    return owner == 'player' ||
        owner == 'legacy' ||
        owner == 'local' ||
        owner.startsWith('local:');
  }

  bool _isWavesLibrary(Map<String, dynamic> account) {
    final key = account['key'];
    if (key is! String) return false;
    final parts = _keyParts(key);
    return parts != null && _isWavesLibraryKey(parts);
  }

  bool _compatibleServer(Object? a, Object? b) =>
      a == null || b == null || a == '' || b == '' || a == b;

  /// Returns the cluster of same-player entries that may safely be combined
  /// for [selected]: a unique library account plus compatible local aliases.
  List<Map<String, dynamic>> _mergeableWavesAccounts(
    Map<String, dynamic> selected,
  ) {
    final playerId = selected['playerId'];
    if (playerId is! String || playerId.isEmpty) return [selected];
    final samePlayer = accounts
        .where((a) => a['playerId'] == playerId)
        .toList();
    if (samePlayer.length <= 1) return samePlayer;
    final libraries = samePlayer.where(_isWavesLibrary).toList();
    if (libraries.length == 1) {
      final canonical = libraries.single;
      final server = canonical['serverId'];
      final aliases = samePlayer
          .where(
            (a) =>
                a['key'] != canonical['key'] &&
                _isWavesAlias(a) &&
                _compatibleServer(a['serverId'], server),
          )
          .toList();
      // 多个本地别名之间若出现不同区服，无法确认指向同一角色，保持隔离。
      if (aliases
              .map((a) => a['serverId'])
              .where((s) => s is String && s.isNotEmpty)
              .toSet()
              .length >
          1) {
        return [selected];
      }
      // Only merge when the selected entry belongs to this canonical cluster.
      if (selected['key'] == canonical['key'] ||
          aliases.any((a) => a['key'] == selected['key'])) {
        return [canonical, ...aliases];
      }
      return [selected];
    }
    if (libraries.isEmpty && samePlayer.every(_isWavesAlias)) {
      final servers = samePlayer
          .map((a) => a['serverId'])
          .where((s) => s is String && s.isNotEmpty)
          .toSet();
      if (servers.length <= 1) return samePlayer;
    }
    return [selected];
  }

  bool _hasSection(Object? section) {
    if (section is! Map) return false;
    if (section['status'] != 'available') return false;
    return section['data'] != null;
  }

  String accountLabel(Map<String, dynamic> account) {
    final samePlayer = accounts
        .where(
          (a) =>
              a['serverId'] == account['serverId'] &&
              a['playerId'] == account['playerId'],
        )
        .toList();
    final name = account['name'];
    return [
      if (samePlayer.length > 1)
        '账号 ${samePlayer.indexWhere((a) => a['key'] == account['key']) + 1}',
      if (account['serverId'] case final String server) '区服 $server',
      'UID ${account['playerId']}',
      if (name is String && name.isNotEmpty) name,
    ].join(' · ');
  }

  List<Map<String, dynamic>> get roles {
    final block = effectiveAccount?['roles'];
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
      if (allowInitialSelection && accounts.length == 1) {
        selectedAccountId = accounts.single['key'] as String;
      } else if (allowInitialSelection &&
          selectedGameId == 'waves' &&
          accountChoices.length == 1 &&
          accounts.isNotEmpty &&
          accounts.every(
            (a) =>
                a['playerId'] == accounts.first['playerId'] &&
                _mergeableWavesAccounts(accounts.first).length ==
                    accounts.length,
          )) {
        // 旧版快照把同一角色拆成多条后可安全合并成一个选项，首次同步直接选中它。
        selectedAccountId = accountChoices.single['key'] as String;
      } else {
        selectedAccountId = null;
      }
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

  /// 同一角色只需展示一条账号选项。旧版快照可能把角色详情、每日数据、
  /// 抽卡/挑战/时长拆成多个同 UID 条目；界面层按 UID 收敛为一个可选项，
  /// 选中后通过 [effectiveAccount] 合并五个分区展示。
  List<Map<String, dynamic>> get accountChoices {
    if (selectedGameId != 'waves') return accounts;
    final seen = <String>{};
    final result = <Map<String, dynamic>>[];
    for (final account in accounts) {
      final playerId = account['playerId'];
      if (playerId is! String || playerId.isEmpty) {
        result.add(account);
        continue;
      }
      final cluster = _mergeableWavesAccounts(account);
      final merged = cluster.length > 1;
      if (!merged) {
        result.add(account);
        continue;
      }
      final representative = cluster.firstWhere(
        _isWavesLibrary,
        orElse: () => cluster.first,
      );
      final dedupe = '$selectedGameId:$playerId:${cluster.map((a) => a['key']).join('|')}';
      if (!seen.add(dedupe)) continue;
      result.add(representative);
    }
    return result;
  }

  String? get selectedChoiceKey {
    final account = selectedAccount;
    if (account == null) return null;
    if (selectedGameId != 'waves') return account['key'] as String?;
    final playerId = account['playerId'];
    if (playerId is! String || playerId.isEmpty) {
      return account['key'] as String?;
    }
    final cluster = _mergeableWavesAccounts(account);
    for (final choice in accountChoices) {
      if (cluster.any((a) => a['key'] == choice['key'])) {
        return choice['key'] as String?;
      }
    }
    return account['key'] as String?;
  }

  String choiceLabel(Map<String, dynamic> account) {
    if (selectedGameId != 'waves') return accountLabel(account);
    final playerId = account['playerId'];
    final cluster = _mergeableWavesAccounts(account);
    String? name;
    String? server;
    for (final entry in cluster) {
      final entryName = entry['name'];
      if (name == null &&
          entryName is String &&
          entryName.isNotEmpty &&
          entryName != '本地记录（未关联账号）') {
        name = entryName;
      }
      if (server == null &&
          entry['serverId'] is String &&
          (entry['serverId'] as String).isNotEmpty) {
        server = entry['serverId'] as String;
      }
    }
    return [
      if (server != null && server.isNotEmpty) '区服 $server',
      'UID $playerId',
      ?name,
    ].join(' · ');
  }

  /// A reader-friendly name for an account choice, falling back to UID when
  /// the snapshot only carries an anonymous local placeholder.
  String choiceTitle(Map<String, dynamic> account) {
    if (selectedGameId != 'waves') {
      final name = account['name'];
      return name is String && name.isNotEmpty
          ? name
          : 'UID ${account['playerId']}';
    }
    for (final entry in _mergeableWavesAccounts(account)) {
      final name = entry['name'];
      if (name is String &&
          name.isNotEmpty &&
          name != '本地记录（未关联账号）') {
        return name;
      }
    }
    return 'UID ${account['playerId']}';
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
        final key = account['key'];
        final parts = key is String ? _keyParts(key) : null;
        if (key is! String ||
            parts == null ||
            !keys.add(key) ||
            !_validAccountIdentity(
              id,
              parts,
              account['playerId'],
              account['serverId'],
            )) {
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

  bool _validAccountIdentity(
    String game,
    List<String> parts,
    Object? playerId,
    Object? serverId,
  ) {
    if ((parts.length != 3 && parts.length != 4) ||
        parts.any((part) => part.trim().isEmpty) ||
        parts.first != game ||
        parts.last != playerId) {
      return false;
    }
    if (parts.length == 4) {
      return serverId is String &&
          serverId.isNotEmpty &&
          parts[2] == serverId;
    }
    if (serverId == null) return true;
    // 仅鸣潮库街区账号的三段 key 允许携带归并后的展示区服；
    // 本地/未关联别名仍必须只用三段 key 时没有区服。
    return game == 'waves' &&
        serverId is String &&
        serverId.isNotEmpty &&
        _isWavesLibraryKey(parts);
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
    selectedGameId == 'waves' ? _context(effectiveAccount).roles : const [],
  );

  Future<String> analyzeGuide(GuidePlan plan) => advisor.guideAdvice(
    settings: settings,
    context: _context(settings.shareAccountData ? effectiveAccount : null),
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
      settings.shareAccountData ? effectiveAccount : null,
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
