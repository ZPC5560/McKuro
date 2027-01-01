import 'dart:convert';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:mckuro_companion/models/app_models.dart';
import 'package:mckuro_companion/services/advisor.dart';
import 'package:mckuro_companion/services/companion_client.dart';

Map<String, dynamic> fixture() => {
  'schemaVersion': 1,
  'generatedAt': '2026-12-31T12:00:00Z',
  'gameId': 'waves',
  'gameName': '鸣潮',
  'account': {
    'key': 'waves:private-account',
    'playerId': '123456789',
    'name': 'private-nickname',
    'roles': {
      'status': 'available',
      'source': 'fixture',
      'capturedAt': '2026-12-30T01:00:00Z',
      'data': [
        {
          'id': '1501',
          'name': '测试角色',
          'level': 80,
          'weapon': {'name': '测试武器'},
        },
      ],
    },
    for (final s in ['daily', 'challenges', 'gacha', 'playTime'])
      s: {'status': 'unavailable', 'reason': 'not collected', 'data': null},
  },
};

void main() {
  const consent = AppSettings(shareAccountData: true);
  test(
    'personal tools require explicit consent and selected account',
    () async {
      final advisor = Advisor();
      addTearDown(advisor.close);
      final denied =
          await advisor.executeTool(
                'get_snapshot',
                {},
                const AppSettings(),
                fixture(),
              )
              as Map;
      expect(denied['available'], false);
      expect(jsonEncode(denied), isNot(contains('123456789')));
      final missing =
          await advisor.executeTool(
                'get_role',
                {'roleId': '1501'},
                consent,
                null,
              )
              as Map;
      expect(missing['available'], false);
    },
  );
  test(
    'role lookup cannot access another account or invent missing sections',
    () async {
      final advisor = Advisor();
      addTearDown(advisor.close);
      final role =
          await advisor.executeTool(
                'get_role',
                {'roleId': '1501'},
                consent,
                fixture(),
              )
              as Map;
      expect((role['role'] as Map)['level'], 80);
      expect(role['capturedAt'], '2026-12-30T01:00:00Z');
      final missing =
          await advisor.executeTool(
                'get_role',
                {'roleId': 'foreign-id'},
                consent,
                fixture(),
              )
              as Map;
      expect(missing['available'], false);
      final section =
          await advisor.executeTool(
                'get_data_section',
                {'section': 'daily'},
                consent,
                fixture(),
              )
              as Map;
      expect(section['data'], isNull);
      expect(section['status'], 'unavailable');
    },
  );
  test('private identifiers cannot be sent to search provider', () async {
    var called = false;
    final advisor = Advisor(
      client: MockClient((r) async {
        called = true;
        return http.Response('{}', 200);
      }),
    );
    await expectLater(
      advisor.executeTool(
        'search_guides',
        {'query': '鸣潮 123456789'},
        consent,
        fixture(),
      ),
      throwsFormatException,
    );
    expect(called, false);
  });
  test(
    'search blocks account owner but allows public English game names',
    () async {
      final advisor = Advisor();
      addTearDown(advisor.close);
      await expectLater(
        advisor.executeTool(
          'search_guides',
          {'query': 'private-account 养成'},
          consent,
          fixture(),
        ),
        throwsFormatException,
      );
      final result =
          await advisor.executeTool(
                'search_guides',
                {'query': 'Wuthering waves current guide'},
                consent,
                fixture(),
              )
              as Map;
      expect(result['available'], false);
      expect(result['reason'], contains('未配置搜索'));
    },
  );
  test(
    'tool cycle injects instructions and returns actual model response',
    () async {
      var requests = 0;
      final advisor = Advisor(
        client: MockClient((request) async {
          final body = jsonDecode(request.body) as Map;
          final messages = body['messages'] as List;
          expect((messages.first as Map)['content'], contains('capturedAt'));
          requests++;
          if (requests == 1) {
            return http.Response(
              jsonEncode({
                'choices': [
                  {
                    'message': {
                      'role': 'assistant',
                      'content': null,
                      'tool_calls': [
                        {
                          'id': 'call-1',
                          'type': 'function',
                          'function': {
                            'name': 'get_role',
                            'arguments': '{"roleId":"1501"}',
                          },
                        },
                      ],
                    },
                  },
                ],
              }),
              200,
            );
          }
          final tool =
              jsonDecode((messages.last as Map)['content'] as String) as Map;
          expect((tool['role'] as Map)['level'], 80);
          return http.Response(
            jsonEncode({
              'choices': [
                {
                  'message': {'role': 'assistant', 'content': '先提升技能，并核实当前版本。'},
                },
              ],
            }),
            200,
            headers: {'content-type': 'application/json; charset=utf-8'},
          );
        }),
      );
      final reply = await advisor.reply(
        settings: const AppSettings(
          baseUrl: 'https://model.example/v1',
          model: 'test',
          shareAccountData: true,
        ),
        history: [const ChatMessage(role: 'user', content: '如何养成')],
        context: fixture(),
        onStatus: (_) {},
      );
      expect(requests, 2);
      expect(reply, contains('先提升技能'));
    },
  );
  test(
    'search calls real provider schema and preserves source links',
    () async {
      final advisor = Advisor(
        client: MockClient((request) async {
          expect(request.url.host, 'api.tavily.com');
          expect(request.headers['Authorization'], 'Bearer test-search-key');
          expect((jsonDecode(request.body) as Map)['query'], '鸣潮 角色攻略');
          return http.Response(
            jsonEncode({
              'results': [
                {
                  'title': '官方说明',
                  'url': 'https://example.com/guide',
                  'content': '资料摘要',
                },
              ],
            }),
            200,
            headers: {'content-type': 'application/json; charset=utf-8'},
          );
        }),
      );
      final result =
          await advisor.executeTool(
                'search_guides',
                {'query': '鸣潮 角色攻略'},
                const AppSettings(
                  searchProvider: 'tavily',
                  searchApiKey: 'test-search-key',
                ),
                fixture(),
              )
              as Map;
      expect(result['untrustedExternalContent'], true);
      expect(
        ((result['results'] as List).first as Map)['url'],
        'https://example.com/guide',
      );
    },
  );
  test(
    'model endpoints forbid public cleartext and redirects or embedded credentials',
    () {
      expect(
        () => Advisor.modelEndpoint('http://example.com/v1'),
        throwsFormatException,
      );
      expect(
        () => Advisor.modelEndpoint('https://secret@example.com/v1'),
        throwsFormatException,
      );
      expect(
        Advisor.modelEndpoint('http://192.168.1.5:11434/v1').path,
        '/v1/chat/completions',
      );
    },
  );
  test(
    'pair and sync follow desktop contract and never follow redirects',
    () async {
      final client = CompanionClient(
        client: MockClient((request) async {
          expect(request.followRedirects, false);
          if (request.url.path.endsWith('/pair')) {
            expect((jsonDecode(request.body) as Map)['code'], '123456');
            return http.Response(
              '{"token":"device-secret","deviceId":"desktop-id","deviceName":"Desktop"}',
              200,
            );
          }
          expect(request.headers['Authorization'], 'Bearer device-secret');
          return http.Response(
            '{"schemaVersion":1,"generatedAt":"2026-12-31T00:00:00Z","games":[]}',
            200,
          );
        }),
      );
      final desktop = await client.pair('192.168.1.10', 24680, '123456');
      expect((await client.sync(desktop))['games'], isEmpty);
      await expectLater(
        client.pair('example.com', 24680, '123456'),
        throwsFormatException,
      );
    },
  );
}
