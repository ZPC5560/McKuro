import 'dart:async';
import 'dart:convert';
import 'package:flutter_test/flutter_test.dart';
import 'package:mckuro_companion/app_state.dart';
import 'package:mckuro_companion/models/app_models.dart';
import 'package:mckuro_companion/services/advisor.dart';
import 'package:mckuro_companion/services/advisor_data.dart';
import 'package:mckuro_companion/services/companion_client.dart';
import 'package:mckuro_companion/services/local_store.dart';

const desktop = PairedDesktop(
  deviceId: 'desk-one',
  deviceName: '测试电脑',
  host: '192.168.1.10',
  port: 24680,
  token: 'fixture',
);

class FixtureStore extends LocalStore {
  Map<String, dynamic>? cached;
  @override
  Future<AppSettings> loadSettings() async =>
      const AppSettings(shareAccountData: true);
  @override
  Future<PairedDesktop?> loadDesktop() async => desktop;
  @override
  Future<Map<String, dynamic>?> loadSnapshot() async => cached;
  @override
  Future<void> saveSnapshot(Map<String, dynamic>? snapshot) async {
    cached = snapshot;
  }
}

class FixtureClient extends CompanionClient {
  late Map<String, dynamic> next;
  @override
  Future<Map<String, dynamic>> sync(PairedDesktop desktop) async => next;
}

class PausingAdvisor extends Advisor {
  final answer = Completer<String>();
  late List<Map<String, dynamic>> received;
  @override
  Future<String> reply({
    required AppSettings settings,
    required List<ChatMessage> history,
    required AdvisorContext context,
    required void Function(String) onStatus,
  }) {
    received = context.roles;
    return answer.future;
  }
}

Map<String, dynamic> player(String owner, String server, String weapon) => {
  'key': 'punish:$owner:$server:42',
  'name': '同名',
  'playerId': '42',
  'serverId': server,
  'roles': {
    'status': 'available',
    'data': [
      {
        'id': '1',
        'name': '同名机体',
        'weapon': {'name': weapon},
        'details': {
          'body': {'bodyId': 1},
        },
      },
    ],
  },
  'daily': {
    'status': 'available',
    'data': {'marker': weapon},
  },
};

Map<String, dynamic> snapshot(List<Map<String, dynamic>> accounts) => {
  'schemaVersion': 1,
  'generatedAt': '2027-01-01T00:00:00Z',
  'games': [
    {'id': 'punish', 'name': '战双帕弥什', 'accounts': accounts},
  ],
};

void main() {
  late FixtureClient client;
  late FixtureStore store;
  late PausingAdvisor advisor;
  late AppState state;
  final first = player('a', '1000', '甲号武器');
  final second = player('b', '1000', '乙号武器');
  final otherServer = player('a', '1002', '异服武器');

  setUp(() {
    client = FixtureClient();
    store = FixtureStore();
    advisor = PausingAdvisor();
    state = AppState(store: store, companion: client, advisor: advisor);
  });
  tearDown(() => state.dispose());

  test(
    'matching UIDs require a choice and the assistant gets only that scope',
    () async {
      await state.initialize();
      client.next = snapshot([first, second, otherServer]);
      await state.sync();
      expect(state.needsAccount, isTrue);
      expect(state.roles, isEmpty);
      expect(state.accounts.map(state.accountLabel).toSet(), hasLength(3));
      await state.sendMessage('还没选择');
      expect(state.messages, isEmpty);
      state.selectAccount('punish:b:1000:42');
      expect(state.error, isNull);
      final reply = state.sendMessage('检查当前机体');
      state.selectAccount('punish:a:1002:42');
      expect(state.selectedAccountId, 'punish:b:1000:42');
      final payload = jsonEncode(advisor.received);
      expect(payload, contains('乙号武器'));
      for (final blocked in [
        'punish:',
        'playerId',
        'serverId',
        '同名',
        'daily',
        '1000',
        'marker',
      ]) {
        expect(payload, isNot(contains(blocked)));
      }
      expect(payload, isNot(contains('甲号武器')));
      expect(payload, isNot(contains('异服武器')));
      advisor.answer.complete('乙号建议');
      await reply;
      expect(state.messages, hasLength(2));
      state.selectAccount('punish:a:1002:42');
      expect(state.messages, isEmpty);
      expect(state.roles.single['weapon']['name'], '异服武器');
      client.next = snapshot([first]);
      await state.sync();
      expect(state.selectedAccount, isNull);
      expect(state.roles, isEmpty);
    },
  );

  test(
    'refuses identities and paired secrets before saving or invoking the advisor',
    () async {
      await state.initialize();
      client.next = snapshot([first, second, otherServer]);
      await state.sync();
      state.selectAccount('punish:b:1000:42');
      for (final input in [
        '查询同名的战绩',
        'UID=123456789',
        '手机 13800000000',
        desktop.token,
        desktop.deviceId,
      ]) {
        await state.sendMessage(input).timeout(const Duration(seconds: 1));
        expect(state.error, contains('请移除'));
        expect(state.messages, isEmpty);
        expect(state.chatting, isFalse);
      }
    },
  );

  test(
    'another desktop cache and conflicting new snapshots cannot replace a selection',
    () async {
      store.cached = {
        ...snapshot([first]),
        'pairedDeviceId': 'desk-two',
      };
      await state.initialize();
      expect(state.snapshot, isNull);
      client.next = snapshot([second]);
      await state.sync();
      expect(store.cached!['pairedDeviceId'], desktop.deviceId);
      final saved = store.cached;
      for (final invalid in [
        snapshot([first, first]),
        snapshot([
          {...first, 'serverId': '1002'},
        ]),
        snapshot([
          {...first, 'key': 'waves:a:42'},
        ]),
        snapshot([
          {...first, 'playerId': '99'},
        ]),
      ]) {
        client.next = invalid;
        await state.sync();
        expect(state.error, isNotNull);
        expect(state.selectedAccountId, 'punish:b:1000:42');
        expect(store.cached, same(saved));
        expect(state.roles.single['weapon']['name'], '乙号武器');
      }
    },
  );

  test(
    'accepts waves library keys whose merged serverId is display metadata',
    () async {
      await state.initialize();
      client.next = {
        'schemaVersion': 1,
        'generatedAt': '2027-01-02T05:20:00Z',
        'games': [
          {
            'id': 'waves',
            'name': '鸣潮',
            'accounts': [
              {
                'key': 'waves:15714568:103242935',
                'playerId': '103242935',
                'serverId': 'China',
                'name': '以椿为鸣',
                'roles': {
                  'status': 'available',
                  'data': [
                    {'id': '1402', 'name': '秧秧'},
                  ],
                },
                'daily': {'status': 'unavailable', 'data': null},
              },
              {
                'key': 'waves:local%3A526781653:China:103242935',
                'playerId': '103242935',
                'serverId': 'China',
                'name': '以椿为鸣',
                'roles': {'status': 'unavailable', 'data': null},
                'daily': {
                  'status': 'available',
                  'data': {'roleName': '以椿为鸣', 'level': 80, 'metrics': []},
                },
              },
              {
                'key': 'waves:player:103050791',
                'playerId': '103050791',
                'serverId': null,
                'name': '本地记录（未关联账号）',
                'roles': {'status': 'unavailable', 'data': null},
                'daily': {'status': 'unavailable', 'data': null},
              },
            ],
          },
          {
            'id': 'punish',
            'name': '战双帕弥什',
            'accounts': [second],
          },
        ],
      };
      await state.sync();
      expect(state.error, isNull);
      expect(store.cached!['pairedDeviceId'], desktop.deviceId);
      expect(state.accounts, hasLength(3));
      final merged = state.effectiveAccountFor(state.accounts.first);
      expect((merged['roles'] as Map)['status'], 'available');
      expect((merged['daily'] as Map)['status'], 'available');
      expect(
        (merged['daily'] as Map)['data']['roleName'],
        '以椿为鸣',
      );
    },
  );

  test(
    'rejects waves snapshots whose server or identity contradicts the key',
    () async {
      await state.initialize();
      client.next = snapshot([second]);
      await state.sync();
      final saved = store.cached;
      final valid = {
        'key': 'waves:15714568:103242935',
        'playerId': '103242935',
        'serverId': 'China',
        'name': '以椿为鸣',
        'roles': {'status': 'unavailable', 'data': null},
        'daily': {'status': 'unavailable', 'data': null},
      };
      for (final invalid in [
        [valid, valid],
        [
          {...valid, 'key': 'waves:player:103242935'},
        ],
        [
          {
            ...valid,
            'key': 'waves:local%3A526781653:China:103242935',
            'serverId': 'Global',
          },
        ],
        [
          {
            ...valid,
            'key': 'waves:local%3A526781653:China:103242935',
            'serverId': null,
          },
        ],
        [
          {...valid, 'playerId': '103050791'},
        ],
        [
          {...valid, 'key': 'punish:15714568:103242935'},
        ],
        [
          {...valid, 'key': 'waves:%:103242935'},
        ],
      ]) {
        client.next = {
          'schemaVersion': 1,
          'generatedAt': '2027-01-02T05:20:00Z',
          'games': [
            {'id': 'waves', 'name': '鸣潮', 'accounts': invalid},
          ],
        };
        await state.sync();
        expect(state.error, isNotNull);
        expect(state.selectedAccountId, 'punish:b:1000:42');
        expect(store.cached, same(saved));
      }
    },
  );
}
