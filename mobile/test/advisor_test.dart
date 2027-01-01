import 'dart:convert';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:mckuro_companion/models/app_models.dart';
import 'package:mckuro_companion/services/advisor.dart';
import 'package:mckuro_companion/services/advisor_data.dart';
import 'package:mckuro_companion/services/waves_guide.dart';
import 'package:mckuro_companion/services/companion_client.dart';

Map<String, dynamic> rawFixture() => {
  'schemaVersion': 1,
  'generatedAt': '2026-12-31T12:00:00Z',
  'gameId': 'waves',
  'gameName': '鸣潮',
  'account': <String, dynamic>{
    'key': 'waves:private-account',
    'playerId': '123456789',
    'name': 'private-nickname',
    'roles': {
      'status': 'available',
      'source': 'fixture',
      'capturedAt': '2026-12-30T01:00:00Z',
      'data': [
        <String, dynamic>{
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

AdvisorContext fixture({bool selected = true}) {
  final account = rawFixture()['account'] as Map<String, dynamic>;
  return AdvisorContext(
    gameId: selected ? 'waves' : null,
    accounts: [account],
    selected: selected ? account : null,
  );
}

void main() {
  const consent = AppSettings(shareAccountData: true);
  test(
    'Waves guide keeps banner and challenge rotations independent in UTC+8',
    () {
      String at(String utc) => wavesGuide(DateTime.parse(utc), '挑战复盘');
      expect(at('2026-12-06T19:59Z'), contains('普攻加成+40%'));
      expect(at('2026-12-06T20:00Z'), contains('目标带异常'));
      expect(at('2026-12-20T19:59Z'), isNot(contains('焚潮')));
      expect(at('2026-12-20T20:00Z'), contains('焚潮'));
      final today = at('2027-01-01T03:00Z');
      for (final s in [
        '共鸣属性',
        '重击',
        '共鸣技能',
        '协奏能量',
        '禁止跨费用互换主词条',
        '延奏技能「好搭档」',
        '再切人提前结束',
        '3.4露西',
        '3.7心',
        '4.0一期',
        '焚潮',
        '目标带异常',
      ]) {
        expect(today, contains(s));
      }
      expect(at('2027-01-03T20:00Z'), isNot(contains('目标带异常')));
      expect(at('2027-01-03T20:00Z'), contains('焚潮'));
      expect(at('2027-01-14T02:00Z'), contains('4.0二期'));
      expect(at('2027-01-17T20:00Z'), isNot(contains('焚潮')));
      expect(at('2027-02-02T12:00Z'), contains('当前卡池未核实'));
    },
  );
  test(
    'challenge review separates verified scores from model suggestions',
    () async {
      final context = fixture();
      context.challenges.add({
        'mode': '冥歌海墟',
        'details': {
          'difficultyList': [
            {'difficulty': 2, 'allScore': 4000},
          ],
        },
      });
      final advisor = Advisor(
        client: MockClient((request) async {
          final messages = jsonDecode(
            utf8.decode(request.bodyBytes),
          )['messages'];
          expect(messages.first['role'], 'system');
          expect(messages.first['content'], contains('同套4费暴击率与4费暴击伤害'));
          expect(messages.first['content'], contains('协奏未满切人与协奏满后切人'));
          expect(messages.last['content'], challengeReviewQuestion);
          return http.Response(
            '{"choices":[{"message":{"content":"test advice"}}]}',
            200,
          );
        }),
      );
      addTearDown(advisor.close);
      final answer = await advisor.reply(
        settings: const AppSettings(
          baseUrl: 'https://model.example/v1',
          model: 'test',
          shareAccountData: true,
        ),
        history: const [
          ChatMessage(role: 'user', content: challengeReviewQuestion),
        ],
        context: context,
        onStatus: (_) {},
      );
      expect(answer, startsWith('### 同步战绩'));
      expect(answer, contains('无尽湍渊 4000 分'));
      expect(answer, endsWith('### 模型建议\n\ntest advice'));
    },
  );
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
                {'name': '测试角色'},
                consent,
                fixture(selected: false),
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
                {'name': '测试角色'},
                consent,
                fixture(),
              )
              as Map;
      expect((role['role'] as Map)['level'], 80);
      expect(role.containsKey('capturedAt'), isFalse);
      final missing =
          await advisor.executeTool(
                'get_role',
                {'name': '其他角色'},
                consent,
                fixture(),
              )
              as Map;
      expect(missing['available'], false);
      final section =
          await advisor.executeTool(
                'get_data_section',
                {'section': 'challenges'},
                consent,
                fixture(),
              )
              as Map;
      expect(section['data'], isNull);
      expect(section['available'], false);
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
          const AppSettings(),
          fixture(),
        ),
        throwsFormatException,
      );
      final result =
          await advisor.executeTool(
                'search_guides',
                {'query': 'Wuthering waves current guide'},
                const AppSettings(),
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
          expect((messages.first as Map)['content'], contains('角色养成'));
          expect((messages.first as Map)['content'], contains('鸣潮为动作角色扮演游戏'));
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
                            'arguments': '{"name":"测试角色"}',
                          },
                        },
                      ],
                    },
                  },
                ],
              }),
              200,
              headers: {'content-type': 'application/json; charset=utf-8'},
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
    'only allowed role and challenge fields can reach an actual model POST',
    () async {
      final account = rawFixture()['account'] as Map<String, dynamic>;
      account.addAll(
        jsonDecode('''{
        "serverId":"server-secret","token":"secret-token","future":"unknown-field",
        "daily":{"data":{"roleName":"private-nickname","energy":"private-daily"}},
        "gacha":{"data":{"records":["private-pull"]}},
        "playTime":{"data":{"hours":"private-hours"}},
        "roles":{"status":"available","reason":"private-warning","data":[{
          "id":"1501","name":"测试角色","level":80,"iconUrl":"https://user.invalid/private-icon",
          "details":{"body":{"bodyName":"private-nickname","level":81,"mobile":"private-mobile"},"userId":"private-user"},
          "weapon":{"weapon":{"weaponName":"月光","deviceId":"private-device","description":"private-description"},"level":70},
          "attributes":[{"attributeName":"攻击","attributeValue":"1680","secret":"private-attribute"},{"attributeName":"暴击","attributeValue":"51.2%"}],
          "echoes":[{"level":25,"cost":4,"phantomProp":{"name":"云闪","owner":"private-owner"},"fetterDetail":{"name":"彻空冥雷"},"mainProps":[{"attributeName":"暴击伤害","attributeValue":"44.0%"}],"subProps":[{"attributeName":"暴击","attributeValue":"6.3%"}]}],
          "skills":[{"skill":{"name":"共鸣技能！","iconUrl":"private-url"},"level":7}]
        }]},
        "challenges":{"status":"available","capturedAt":"private-timestamp","data":[
          {"mode":"tower","details":{"userId":"private-id","difficultyList":[
            {"difficultyName":"深境区","towerAreaList":[{"star":0,"maxStar":12,
             "floorList":[{"roleList":[{"roleId":1501,"userId":"private-id"},{"roleId":123456789}]}]}]}
          ]}},
          {"mode":"slash","details":{"difficultyList":[{"difficulty":1,"allScore":12345,"maxScore":10000}]}},
          {"mode":"unknown-field","details":{"name":"private-name"}}
        ]}
      }''')
            as Map<String, dynamic>,
      );
      final context = AdvisorContext(
        gameId: 'waves',
        accounts: [account],
        selected: account,
      );
      expect(
        jsonEncode(context.challengeSummary()),
        isNot(contains('floorList')),
      );
      expect(context.roles.single['weapon']['武器名称'], '月光');
      expect(context.roles.single['echoes'].single['声骸单件'], '云闪');
      expect(context.roles.single['echoes'].single['合鸣套装'], '彻空冥雷');
      final review = AdvisorContext.reviewBuild(context.roles.single);
      expect(jsonEncode(review), isNot(contains('云闪')));
      expect(review['合鸣套装件数'].single, {'套装': '彻空冥雷', '件数': 1});
      expect(review['echoes'].single['cost'], 4);
      expect(review['echoes'].single['主词条'], ['暴击伤害']);
      expect(jsonEncode(review), contains('51.2%'));
      expect(jsonEncode(review), isNot(contains('6.3%')));
      expect(jsonEncode(review), isNot(contains('44.0%')));
      expect(context.roles.single['echoes'].single['声骸单件'], '云闪');
      final overview = context.summary()['challenges'] as List;
      expect(overview.first['成绩'].single['已获星数'], 0);
      expect(overview.first['成绩'].single['总星数'], 12);
      expect(overview.last['成绩'].single['难度'], '再生海域');
      expect(overview.last['成绩'].single['积分'], 12345);
      expect(context.challengeReport(), contains('深境区 0/12 星'));
      expect(context.challengeReport(), contains('再生海域 12345 分'));
      expect(context.challengeReport(), isNot(contains('private-')));
      final direct = Advisor();
      addTearDown(direct.close);
      final details = await direct.executeTool(
        'get_data_section',
        {'section': 'challenges', 'mode': '逆境深塔'},
        consent,
        context,
      );
      expect(jsonEncode(details), contains('"roleList":["测试角色"]'));
      expect(jsonEncode(details), isNot(contains('123456789')));
      var calls = 0;
      final advisor = Advisor(
        client: MockClient((request) async {
          calls++;
          expect(request.url.host, 'model.example');
          expect(request.followRedirects, false);
          final text = utf8.decode(request.bodyBytes);
          for (final blocked in [
            'private-',
            'secret-token',
            '123456789',
            'server-secret',
            'unknown-field',
            'capturedAt',
            'playerId',
            'userId',
            'serverId',
            'iconUrl',
            'generatedAt',
            'gacha',
            'playTime',
            'daily',
            'search_guides',
            'mobile',
            'deviceId',
            'roleId',
            'tool-secret',
          ]) {
            expect(text, isNot(contains(blocked)));
          }
          final body = jsonDecode(text) as Map;
          final functions = (body['tools'] as List).map(
            (t) => t['function']['name'],
          );
          expect(functions, ['get_snapshot', 'get_role', 'get_data_section']);
          if (calls == 1) {
            return http.Response(
              jsonEncode({
                'choices': [
                  {
                    'message': {
                      'role': 'assistant',
                      'content': 'tool-secret',
                      'tool_calls': [
                        for (final entry in {
                          'get_snapshot': <String, String>{},
                          'get_role': {'name': '测试角色'},
                          'get_data_section': {'section': 'challenges'},
                        }.entries)
                          {
                            'id': 'call-${entry.key}',
                            'type': 'function',
                            'extra': 'tool-secret',
                            'function': {
                              'name': entry.key,
                              'arguments': jsonEncode(entry.value),
                            },
                          },
                      ],
                    },
                  },
                ],
              }),
              200,
              headers: {'content-type': 'application/json; charset=utf-8'},
            );
          }
          final results = (body['messages'] as List)
              .where((m) => m['role'] == 'tool')
              .map((m) => jsonDecode(m['content']))
              .toList();
          expect(results, hasLength(3));
          final values = jsonEncode(results);
          for (final allowed in [
            '测试角色',
            '月光',
            '云闪',
            '6.3%',
            '1680',
            '共鸣技能！',
            '深境区',
            '"star":0',
            '"maxStar":12',
          ]) {
            expect(values, contains(allowed));
          }
          return http.Response(
            '{"choices":[{"message":{"content":"ok"}}]}',
            200,
          );
        }),
      );
      addTearDown(advisor.close);
      await advisor.reply(
        settings: const AppSettings(
          baseUrl: 'https://model.example/v1',
          model: 'test',
          shareAccountData: true,
        ),
        history: const [
          ChatMessage(role: 'user', content: 'private-nickname'),
          ChatMessage(role: 'assistant', content: 'private-account'),
          ChatMessage(role: 'user', content: '分析角色短板和挑战'),
        ],
        context: context,
        onStatus: (_) {},
      );
      expect(calls, 2);
    },
  );

  test(
    'unapproved tools, unrelated sections and private text never leave the phone',
    () async {
      var sent = 0;
      final advisor = Advisor(
        client: MockClient((_) async {
          sent++;
          return http.Response('{}', 200);
        }),
      );
      addTearDown(advisor.close);
      const config = AppSettings(
        baseUrl: 'https://model.example/v1',
        model: 'test',
        shareAccountData: true,
        searchApiKey: 'key',
      );
      for (final section in [
        'daily',
        'gacha',
        'playTime',
        'account',
        'roles',
        'credentials',
      ]) {
        await expectLater(
          advisor.executeTool(
            'get_data_section',
            {'section': section},
            config,
            fixture(),
          ),
          throwsFormatException,
        );
      }
      await expectLater(
        advisor.executeTool(
          'search_guides',
          {'query': '鸣潮 角色攻略'},
          config,
          fixture(),
        ),
        throwsFormatException,
      );
      for (final question in [
        '手机 138 0000 0000',
        '验证码：１２３４５６',
        'private-account',
        'private-nickname',
        'user@example.com',
        'UID 123456789',
        'token: fixture',
      ]) {
        await expectLater(
          advisor.reply(
            settings: config,
            history: [ChatMessage(role: 'user', content: question)],
            context: fixture(),
            onStatus: (_) {},
          ),
          throwsFormatException,
        );
      }
      expect(sent, 0);
    },
  );

  test(
    'Punish builds and challenge scores do not carry identity or Waves guidance',
    () async {
      final account =
          jsonDecode('''{
      "key":"punish:private-owner:1002:111222333","name":"private-player","serverId":"1002",
      "roles":{"status":"available","data":[{"id":"5001","name":"测试机体",
        "weapon":{"weapon":{"name":"极昼","iconUrl":"private-icon"}},
        "details":{"body":{"fightAbility":7020,"userId":"private-user"},"chipSuitList":[{"name":"测试意识","num":4}]}}]},
      "challenges":{"status":"available","data":[{"mode":"PrisonerCage","details":{
        "prisonerCage":{"totalPoint":0,"bossFightInfoList":[{"boss":{"name":"训练场","deviceId":"private-device"}}]}}}]}
    }''')
              as Map<String, dynamic>;
      final context = AdvisorContext(
        gameId: 'punish',
        accounts: [account],
        selected: account,
      );
      expect(context.blocks('private-owner'), isTrue);
      final fields = jsonEncode([context.roles, context.challenges]);
      expect(fields, isNot(contains('private-')));
      expect(fields, contains('测试意识'));
      expect(fields, contains('"totalPoint":0'));
      final advisor = Advisor(
        client: MockClient((request) async {
          expect(
            utf8.decode(request.bodyBytes),
            isNot(contains('鸣潮为动作角色扮演游戏')),
          );
          return http.Response(
            '{"choices":[{"message":{"content":"ok"}}]}',
            200,
          );
        }),
      );
      addTearDown(advisor.close);
      await advisor.reply(
        settings: const AppSettings(
          baseUrl: 'https://model.example/v1',
          model: 'test',
          shareAccountData: true,
        ),
        history: const [ChatMessage(role: 'user', content: '检查机体')],
        context: context,
        onStatus: (_) {},
      );
    },
  );

  test(
    'tool injection cannot send prohibited data or invoke search during personal analysis',
    () async {
      for (final invalid in ['daily', 'gacha', 'playTime', 'search_guides']) {
        var requests = 0;
        final advisor = Advisor(
          client: MockClient((request) async {
            requests++;
            expect(request.url.host, 'model.example');
            final tool = invalid == 'search_guides'
                ? 'search_guides'
                : 'get_data_section';
            return http.Response(
              jsonEncode({
                'choices': [
                  {
                    'message': {
                      'tool_calls': [
                        {
                          'id': 'call',
                          'function': {
                            'name': tool,
                            'arguments': jsonEncode({'section': invalid}),
                          },
                        },
                      ],
                    },
                  },
                ],
              }),
              200,
            );
          }),
        );
        addTearDown(advisor.close);
        await expectLater(
          advisor.reply(
            settings: const AppSettings(
              baseUrl: 'https://model.example/v1',
              model: 'test',
              searchApiKey: 'secret',
              shareAccountData: true,
            ),
            history: const [ChatMessage(role: 'user', content: '分析角色')],
            context: fixture(),
            onStatus: (_) {},
          ),
          throwsFormatException,
        );
        expect(requests, 1);
      }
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
