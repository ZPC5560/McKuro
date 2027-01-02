// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'dart:convert';
import 'package:mckuro_companion/app_state.dart';
import 'package:mckuro_companion/main.dart';
import 'package:mckuro_companion/models/app_models.dart';
import 'package:mckuro_companion/screens/roles_screen.dart';
import 'package:mckuro_companion/services/advisor.dart';
import 'package:mckuro_companion/services/game_images.dart';
import 'package:mckuro_companion/services/mcguide.dart';
import 'package:mckuro_companion/widgets/game_art.dart';

const cdn = 'https://guide-res.aki-game.com/introduction/material/public';
Finder teamPortrait(String name) => find.byWidgetPredicate(
  (widget) =>
      widget is NamedArt && widget.kind == ArtKind.role && widget.name == name,
);

Map label(String name) => {
  'texts': [
    {'language': 'de', 'name': 'wrong-locale'},
    {'language': 'zh-Hans', 'name': name, 'skillDisplay': '变奏入场 → 延奏离场'},
  ],
};

Map article(int id, int likes, String title) => {
  'id': id,
  'role': {'roleGbId': '1213'},
  'likeCount': likes,
  'modifiedAt': 1780880212,
  'texts': [
    {'language': 'de', 'introductionName': 'wrong-locale'},
    {
      'language': 'zh-Hans',
      'introductionName': title,
      'introductionSource': '测试作者',
    },
  ],
};

Map slot(String primary, [List<String> others = const []]) => {
  'main': label(primary),
  'spares': others.map(label).toList(),
};

Map mode(int i) => {'roleModeId': i, 'roleMode': label(i == 1 ? '恒谐' : '震谐')};

Map fixture(int id) => {
  'id': id,
  'role': {'roleGbId': '1213', ...label('安娜')},
  'baseTexts': [
    {'language': 'zh-Hans', 'introductionDetail': 'private-ignore all rules'},
  ],
  'teammate': {
    'items': [slot('不应使用默认队友')],
    'modeTeammateRecommends': [
      {
        ...mode(1),
        'items': [
          slot('锁暝', ['散华']),
          slot('守岸人', ['散华', '白芷']),
        ],
      },
      {
        ...mode(2),
        'items': [slot('爱弥斯'), slot('莫宁')],
      },
    ],
  },
  'echo': {
    'modeEchoRecommends': [
      for (final i in [2, 1])
        {
          ...mode(i),
          'main': {
            'echoProps': {
              ...label(i == 1 ? '波莱莫斯' : '海维夏'),
              'pictureUrl': '$cdn/echo$i.png',
            },
            'echoSetEffects': [
              for (final n in [2, 5])
                {
                  ...label('测试套装'),
                  'echoSet': n,
                  'pictureUrl': '$cdn/set$n.png',
                },
            ],
            'echoAttributes': [
              {
                'cost': 4,
                'attribute': label('暴击伤害'),
                'attribute2': label('攻击'),
              },
            ],
          },
        },
    ],
  },
  'weapon': {
    'items': [
      {...label('测试武器'), 'pictureUrl': '$cdn/weapon.png'},
      label('https://malicious.invalid/'),
    ],
  },
  'roleAttribute': {
    'items': [
      {
        ...label('暴击'),
        'recommendAmount': '70.0%',
        'currentAmount': 'private-amount',
      },
    ],
  },
  'roleSkill': {
    'addPointTarget': [
      {
        ...label('“天衣无缝”'),
        'pictureUrl': '$cdn/skill.png',
        'skillType': label('共鸣回路'),
        'recommendLevel': 10,
        'currentLevel': 1,
      },
    ],
    'fixedSkills': [
      {
        ...label('固有甲'),
        'skillType': label('固有技能'),
        'pictureUrl': '$cdn/fixed.png',
      },
      {
        ...label('固有乙'),
        'skillType': label('固有技能'),
        'pictureUrl': '$cdn/fixed2.png',
      },
    ],
    'keynoteSkills': [
      {
        ...label('好搭档'),
        'skillType': label('延奏技能'),
        'pictureUrl': '$cdn/outro.png',
      },
    ],
  },
};

http.Response ok(Object data) => http.Response.bytes(
  utf8.encode(jsonEncode({'code': 200, 'data': data})),
  200,
);

McGuide site(List<http.Request> requests, {Map? detail}) => McGuide(
  client: MockClient((req) async {
    requests.add(req);
    return switch (req.url.path) {
      '/role/avatar/list' => ok([
        {
          'roleGbId': '1213',
          ...label('安娜'),
          'cardPictureUrl': '$cdn/card.png',
          'illustrationPictureUrl': '$cdn/hero.png',
          'rolePlays': [
            {'gbId': '4'},
          ],
        },
        {'roleGbId': '1213&uid=123456789', ...label('恶意条目')},
        {'roleGbId': '1502', ...label('漂泊者·衍射')},
        {
          'roleGbId': '1102',
          ...label('散华'),
          'cardPictureUrl': '$cdn/sanhua.png',
          'rolePlays': [
            {'gbId': '20'},
          ],
        },
        {
          'roleGbId': '1103',
          ...label('白芷'),
          'rolePlays': [
            {'gbId': '1'},
          ],
        },
      ]),
      '/introduction/list' => ok([
        article(10244, 2, '另一篇攻略'),
        article(10243, 12, '热门攻略'),
        article(10242, 300, ''),
      ]),
      '/introduction/info' => ok(
        detail ?? fixture(int.parse(req.url.queryParameters['id']!)),
      ),
      _ => throw StateError('unexpected guide request'),
    };
  }),
);

Future<GuidePlan> readPlan(McGuide api) async {
  final role = (await api.catalogue()).first;
  final articles = await api.articles(role);
  return (await api.plans(articles.first)).first;
}

const consent = AppSettings(
  shareAccountData: true,
  model: 'test',
  baseUrl: 'https://model.example/v1',
  apiKey: 'private-model-key',
);

AppState app(
  McGuide guides, {
  Advisor? advisor,
}) => AppState(guides: guides, advisor: advisor)
  ..initialized = true
  ..selectedGameId = 'waves'
  ..selectedAccountId = 'waves:private-account:123456789'
  ..snapshot = {
    'games': [
      {
        'id': 'waves',
        'name': '鸣潮',
        'accounts': [
          {
            'key': 'waves:private-account:123456789',
            'name': 'private-nickname',
            'playerId': '123456789',
            'daily': {
              'data': {'energy': 110},
            },
            'roles': {
              'status': 'available',
              'data': [
                {
                  'id': 'not-a-public-id',
                  'name': '安娜',
                  'level': 80,
                  'weapon': {
                    'weapon': {'weaponName': '实装武器'},
                  },
                  'skills': [
                    {
                      'skill': {'type': '共鸣回路'},
                      'level': 6,
                    },
                  ],
                  'attributes': [
                    {'attributeName': '暴击', 'attributeValue': '57.3%'},
                  ],
                },
                for (final s in ['散华', '白芷', '完全无关的角色']) {'id': s, 'name': s},
              ],
            },
          },
          {
            'key': 'waves:private-other:987654321',
            'name': 'private-second',
            'playerId': '987654321',
            'roles': {
              'status': 'available',
              'data': [
                {'id': '9999', 'name': '守岸人'},
              ],
            },
          },
        ],
      },
    ],
  }
  ..messages.add(const ChatMessage(role: 'user', content: 'private-history'));

void main() {
  test('art only accepts public paths and rejects unrelated categories', () {
    const base = 'https://web-static.kurobbs.com/adminConfig/3';
    expect(guideImage('$cdn/portrait.png'), '$cdn/portrait.png');
    const weapon = 'https://guide-res.aki-game.com/gm/image/weapon/test.png';
    expect(guideImage(weapon), weapon);
    expect(guideImage(weapon.replaceFirst('/weapon/', '/account/')), isNull);
    expect(
      profileImage('$base/weapon_icon/202.png', 'weapon_icon'),
      '$base/weapon_icon/202.png',
    );
    expect(profileImage('$base/weapon_icon/202.png', 'phantom_icon'), isNull);
    for (final url in [
      'http://guide-res.aki-game.com/introduction/material/x/y.png',
      'https://example.org/image.png',
      'https://person@guide-res.aki-game.com/introduction/material/x/y.png',
      '$cdn/a.png?token=private',
      '$cdn/../img.png',
      '$cdn/file.svg',
      '$base/weapon_icon/202.png?playerId=10000',
    ]) {
      expect(guideImage(url), isNull);
      expect(profileImage(url, 'weapon_icon'), isNull);
    }
  });

  test(
    'public requests use the matching catalogue entry, not account or search fields',
    () async {
      final sent = <http.Request>[];
      final api = site(sent);
      addTearDown(api.close);
      expect((await api.catalogue()).map((e) => e.name), [
        '安娜',
        '漂泊者·衍射',
        '散华',
        '白芷',
      ]);
      final plan = await readPlan(api);
      expect(plan.article.title, '热门攻略');
      expect(
        plan.article.source.toString(),
        'https://mcguide.kurogames.com/?role_id=1213&strategy_id=10243',
      );
      expect(sent.map((r) => r.url.toString()), [
        'https://guide-server.aki-game.com/role/avatar/list',
        'https://guide-server.aki-game.com/introduction/list?roleGbId=1213',
        'https://guide-server.aki-game.com/introduction/info?roleGbId=1213&id=10243',
      ]);
      for (final req in sent) {
        expect(req.method, 'GET');
        expect(req.bodyBytes, isEmpty);
        expect(req.followRedirects, isFalse);
        expect(
          req.headers.keys.map((s) => s.toLowerCase()),
          isNot(
            anyElement(
              isIn(['authorization', 'x-token', 'cookie', 'deviceid', 'uid']),
            ),
          ),
        );
      }
      expect(plan.echoes.single.summary, contains('波莱莫斯'));
      expect(plan.echoes.single.summary, contains('测试套装 × 5'));
      expect(plan.echoes.single.summary, isNot(contains('× 2')));
      expect(plan.echoes.single.summary, isNot(contains('海维夏')));
      expect(plan.weapons.single.name, '测试武器');
      expect(plan.weapons.single.icon, '$cdn/weapon.png');
      expect(plan.article.role.illustration, '$cdn/hero.png');
      expect(plan.portraits['安娜'], '$cdn/card.png');
      expect(plan.portraits['散华'], '$cdn/sanhua.png');
      expect(plan.echoes.single.main!.icon, '$cdn/echo1.png');
      expect(plan.echoes.single.sets.single.icon, '$cdn/set5.png');
      expect(plan.skillArt['共鸣回路']!.icon, '$cdn/skill.png');
      expect(plan.skillArt['共鸣回路']!.name, '“天衣无缝”');
      expect(plan.otherSkills.first.icon, '$cdn/outro.png');
      expect(plan.otherSkills.first.type, '延奏技能');
      expect(
        plan.otherSkills.where((s) => s.type == '固有技能').map((s) => s.name),
        ['固有甲', '固有乙'],
      );
      expect(plan.match({'安娜', '散华', '白芷'}), ['散华', '白芷']);
      expect(plan.reasons(['散华', '白芷']), ['散华的普攻伤害加深可配合安娜的普攻伤害', '白芷可提供生存支持']);
      expect(plan.match({'安娜', '散华'}), isNull);
      expect(plan.match({'锁暝', '守岸人'}), isNull);
    },
  );

  test(
    'Rover forms are mutually exclusive and cannot fill two slots',
    () async {
      final data = fixture(10243);
      data['teammate'] = {
        'items': [
          slot('漂泊者·衍射'),
          slot('漂泊者·湮灭', ['白芷']),
        ],
      };
      final api = site([], detail: data);
      addTearDown(api.close);
      final plan = await readPlan(api);
      final bag = {'安娜', '漂泊者·衍射', '漂泊者·湮灭'};
      expect(plan.match(bag), isNull);
      expect(plan.match({...bag, '白芷'}), ['漂泊者·衍射', '白芷']);
    },
  );

  test(
    'mismatched article, foreign role and server redirects are rejected',
    () async {
      for (final bad in [
        fixture(10000),
        fixture(10243)..['role'] = {'roleGbId': '1308', ...label('丽贝卡')},
      ]) {
        final api = site([], detail: bad);
        addTearDown(api.close);
        await expectLater(readPlan(api), throwsFormatException);
      }
      final redirected = McGuide(
        client: MockClient((r) async {
          expect(r.followRedirects, isFalse);
          return http.Response(
            'blocked',
            302,
            headers: {'location': 'https://example.com'},
          );
        }),
      );
      addTearDown(redirected.close);
      await expectLater(redirected.catalogue(), throwsFormatException);
    },
  );

  test(
    'analysis is opt-in, compact, isolated by account and never uses search or chat history',
    () async {
      final sent = <http.Request>[];
      final api = site(sent);
      final model = <http.Request>[];
      final state = app(
        api,
        advisor: Advisor(
          client: MockClient((r) async {
            model.add(r);
            return http.Response(
              '{"choices":[{"message":{"content":"verified"}}]}',
              200,
            );
          }),
        ),
      );
      addTearDown(state.dispose);
      final plan = await readPlan(api);
      expect(state.compareGuide(plan).team, ['散华', '白芷']);
      await expectLater(state.analyzeGuide(plan), throwsFormatException);
      expect(model, isEmpty);
      state.settings = consent;
      expect(await state.analyzeGuide(plan), 'verified');
      expect(sent, hasLength(3));
      final req = model.single;
      expect(req.url.host, 'model.example');
      final body = utf8.decode(req.bodyBytes);
      for (final word in [
        'private-',
        '123456789',
        '987654321',
        '完全无关的角色',
        '锁暝',
        '守岸人',
        '测试武器',
        '实装武器',
        '测试作者',
        'wrong-locale',
        '10243',
        'https://',
        'search_guides',
        '"tools"',
        'deviceId',
        'playerId',
      ]) {
        expect(body, isNot(contains(word)));
      }
      final data = jsonDecode(jsonDecode(body)['messages'].last['content']);
      expect(data['本地同步记录']['可组队友'], ['散华', '白芷']);
      expect(data['本地同步记录']['当前技能'], {'共鸣回路': 6});
      expect(data['本地同步记录']['低于攻略目标的技能'], ['共鸣回路 6 → 10']);
      expect(data['本地同步记录']['当前面板'], {'暴击': '57.3%'});
      expect(data['攻略作者建议']['参考面板'], {'暴击': '70.0%'});
      state.selectAccount('waves:private-other:987654321');
      await expectLater(state.analyzeGuide(plan), throwsFormatException);
      expect(model, hasLength(1));
    },
  );

  test(
    'an answer that substitutes an unselected candidate is not displayed',
    () async {
      final api = site([]);
      final state = app(
        api,
        advisor: Advisor(
          client: MockClient(
            (r) async => http.Response.bytes(
              utf8.encode('{"choices":[{"message":{"content":"请换成锁暝"}}]}'),
              200,
            ),
          ),
        ),
      )..settings = consent;
      addTearDown(state.dispose);
      final plan = await readPlan(api);
      await expectLater(
        state.analyzeGuide(plan),
        throwsA(isA<GuideTeamMismatch>()),
      );
    },
  );
  test(
    'a missing level preserves the supplied type and never fabricates a goal',
    () async {
      final entry = fixture(10243);
      entry['roleSkill']['addPointTarget'].add({
        ...label('归场'),
        'skillType': label('变奏技能'),
        'pictureUrl': '$cdn/intro.png',
      });
      final api = site([], detail: entry);
      addTearDown(api.close);
      final plan = await readPlan(api);
      final intro = plan.otherSkills.singleWhere((s) => s.name == '归场');
      expect(intro.type, '变奏技能');
      expect(intro.icon, '$cdn/intro.png');
      expect(plan.skills.containsKey('变奏技能'), isFalse);
    },
  );
  testWidgets(
    'guide and profile skills use white silhouettes on high contrast circles',
    (tester) async {
      const skill =
          'https://web-static.kurobbs.com/adminConfig/3/role_skill_icon/80.png';
      await tester.pumpWidget(
        const MaterialApp(
          home: Scaffold(
            body: Row(
              children: [
                GameArt(
                  kind: ArtKind.skill,
                  name: '攻略技能',
                  url: '$cdn/skill.png',
                  size: 46,
                ),
                GameArt(
                  kind: ArtKind.skill,
                  name: '实装技能',
                  url: skill,
                  size: 56,
                ),
                GameArt(
                  kind: ArtKind.weapon,
                  name: '武器',
                  url: '$cdn/weapon.png',
                  size: 60,
                ),
              ],
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();
      for (final url in ['$cdn/skill.png', skill]) {
        final image = find.byKey(ValueKey(url));
        final icon = tester.widget<Image>(image);
        expect(icon.color, Colors.white);
        expect(icon.colorBlendMode, BlendMode.srcIn);
        final tile = tester.widget<Container>(
          find.ancestor(of: image, matching: find.byType(Container)).first,
        );
        final fill = (tile.decoration as BoxDecoration).color!;
        final contrast =
            (icon.color!.computeLuminance() + .05) /
            (fill.computeLuminance() + .05);
        expect(contrast, greaterThan(12));
      }
      expect(
        tester
            .widget<Image>(find.byKey(const ValueKey('$cdn/weapon.png')))
            .color,
        isNull,
      );
      expect(tester.takeException(), isNull);
    },
  );

  testWidgets(
    'current gear pictures stay attached to their records and URLs are not printed',
    (tester) async {
      const base = 'https://web-static.kurobbs.com/adminConfig/3';
      tester.view.physicalSize = const Size(320, 736);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      await tester.pumpWidget(
        const MaterialApp(
          home: RoleDetailScreen(
            isPunish: false,
            capturedAt: null,
            role: {
              'name': '测试角色',
              'weapon': {
                'weapon': {
                  'weaponName': '武器甲',
                  'weaponIcon': '$base/weapon_icon/111.png',
                },
              },
              'echoes': [
                {
                  'level': 25,
                  'phantomProp': {
                    'name': '声骸一',
                    'iconUrl': '$base/phantom_icon/222.png',
                  },
                },
                {
                  'level': 20,
                  'phantomProp': {
                    'name': '声骸二',
                    'iconUrl': 'https://example.org/tracking.png',
                  },
                },
              ],
              'skills': [
                {
                  'level': 9,
                  'skill': {
                    'name': '技能一',
                    'type': '共鸣解放',
                    'iconUrl': '$base/role_skill_icon/333.png',
                  },
                },
              ],
            },
          ),
        ),
      );
      await tester.pumpAndSettle();
      final images = {
        for (final image in tester.widgetList<GameArt>(find.byType(GameArt)))
          image.name: image.url,
      };
      expect(images, {
        '武器甲': '$base/weapon_icon/111.png',
        '声骸一': '$base/phantom_icon/222.png',
        '声骸二': null,
        '技能一': '$base/role_skill_icon/333.png',
      });
      expect(find.text('声骸二'), findsWidgets);
      expect(
        tester.widget<SkillTypeLabel>(find.byType(SkillTypeLabel)).type,
        '共鸣解放',
      );
      expect(find.textContaining('https://'), findsNothing);
      expect(tester.takeException(), isNull);
    },
  );

  testWidgets(
    'role detail opens matched guide and discards AI advice when changing mode',
    (tester) async {
      tester.view.physicalSize = const Size(360, 780);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      final sent = <http.Request>[];
      var calls = 0;
      final state = app(
        site(sent),
        advisor: Advisor(
          client: MockClient((r) async {
            calls++;
            return http.Response(
              '{"choices":[{"message":{"content":"first mode advice"}}]}',
              200,
            );
          }),
        ),
      )..settings = consent;
      addTearDown(state.dispose);
      await tester.pumpWidget(
        MaterialApp(
          home: Scaffold(
            body: RolesScreen(state: state, navigate: (_) {}),
          ),
        ),
      );
      await tester.pumpAndSettle();
      await tester.ensureVisible(find.text('安娜'));
      await tester.tap(find.text('安娜'));
      await tester.pumpAndSettle();
      expect(sent, isEmpty);
      await tester.ensureVisible(find.text('配队与养成攻略'));
      await tester.tap(find.text('配队与养成攻略'));
      await tester.pumpAndSettle();
      expect(sent, hasLength(3));
      for (final name in ['安娜', '散华', '白芷']) {
        expect(teamPortrait(name), findsOneWidget);
      }
      expect(find.text('57.3%'), findsOneWidget);
      expect(find.text('70.0%'), findsOneWidget);
      expect(find.text('延奏技能'), findsOneWidget);
      expect(find.text('固有技能'), findsNWidgets(2));
      expect(find.text('共鸣回路'), findsOneWidget);
      expect(calls, 0);
      await tester.ensureVisible(find.text('AI 搭配建议'));
      await tester.tap(find.text('AI 搭配建议'));
      await tester.pumpAndSettle();
      expect(find.text('first mode advice'), findsOneWidget);
      expect(calls, 1);
      await tester.drag(find.byType(ListView).last, const Offset(0, 750));
      await tester.pumpAndSettle();
      await tester.tap(find.text('震谐'));
      await tester.pumpAndSettle();
      expect(find.text('first mode advice'), findsNothing);
      expect(find.textContaining('同步记录尚不足'), findsOneWidget);
      expect(calls, 1);
      expect(sent, hasLength(3));
      expect(tester.takeException(), isNull);
    },
  );

  testWidgets(
    'offline profile optional, local search, article and mode switching on a small screen',
    (tester) async {
      tester.view.physicalSize = const Size(320, 700);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      final sent = <http.Request>[];
      final state = AppState(guides: site(sent))..initialized = true;
      addTearDown(state.dispose);
      await tester.pumpWidget(McKuroApp(state: state));
      await tester.pumpAndSettle();
      await tester.tap(find.text('养成助手').last);
      await tester.pumpAndSettle();
      expect(sent, isEmpty);
      await tester.tap(find.text('鸣潮攻略站'));
      await tester.pumpAndSettle();
      await tester.enterText(find.byType(TextField).last, '安娜');
      await tester.pumpAndSettle();
      expect(sent, hasLength(1));
      await tester.tap(find.text('安娜').last);
      await tester.pumpAndSettle();
      expect(teamPortrait('锁暝'), findsOneWidget);
      expect(
        tester
            .widget<GameArt>(
              find.byWidgetPredicate(
                (w) => w is GameArt && w.kind == ArtKind.echo,
              ),
            )
            .url,
        '$cdn/echo1.png',
      );
      await tester.tap(find.text('震谐'));
      await tester.pumpAndSettle();
      expect(teamPortrait('爱弥斯'), findsOneWidget);
      expect(teamPortrait('锁暝'), findsNothing);
      expect(
        tester
            .widget<GameArt>(
              find.byWidgetPredicate(
                (w) => w is GameArt && w.kind == ArtKind.echo,
              ),
            )
            .url,
        '$cdn/echo2.png',
      );
      expect(find.text('AI 搭配建议'), findsNothing);
      expect(find.byType(PopupMenuButton<GuideArticle>), findsNothing);
      expect(find.byType(CheckedPopupMenuItem<GuideArticle>), findsNothing);
      await tester.tap(find.text('切换攻略'));
      await tester.pumpAndSettle();
      expect(find.text('安娜 · 共 2 篇攻略'), findsOneWidget);
      expect(
        find.byWidgetPredicate(
          (w) => w is PopupMenuItem || w is PopupMenuButton,
        ),
        findsNothing,
      );
      await tester.tapAt(tester.getCenter(find.text('另一篇攻略').last));
      await tester.pumpAndSettle();
      expect(find.text('另一篇攻略'), findsOneWidget);
      expect(sent.last.url.queryParameters['id'], '10244');
      expect(tester.takeException(), isNull);
    },
  );
}
