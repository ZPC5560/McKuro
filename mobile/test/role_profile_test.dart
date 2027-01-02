// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:mckuro_companion/app_state.dart';
import 'package:mckuro_companion/screens/overview_screen.dart';
import 'package:mckuro_companion/screens/roles_screen.dart';
import 'package:mckuro_companion/services/snapshot_summary.dart';
import 'package:mckuro_companion/widgets/role_profile.dart';

Map<String, dynamic> available(Object data) => {
  'status': 'available',
  'source': 'desktop-cache',
  'capturedAt': '2027-01-01T10:40:00Z',
  'reason': null,
  'data': data,
};

Map<String, dynamic> unavailable(String reason) => {
  'status': 'unavailable',
  'source': 'desktop-cache',
  'capturedAt': null,
  'reason': reason,
  'data': null,
};

Map<String, dynamic> splitWavesSnapshot() => {
  'schemaVersion': 1,
  'generatedAt': '2027-01-01T10:40:00Z',
  'games': [
    {
      'id': 'waves',
      'name': '鸣潮',
      'accounts': [
        {
          'key': 'waves:15714568:103242935',
          'playerId': '103242935',
          'serverId': null,
          'name': null,
          'roles': available([
            {
              'id': '1505',
              'name': '守岸人',
              'level': 90,
              'rarity': 5,
              'element': '衍射',
              'attributeId': 5,
              'iconUrl':
                  'https://web-static.kurobbs.com/adminConfig/27/role_icon/1727419309663.png',
              'picUrl':
                  'https://web-static.kurobbs.com/adminConfig/27/role_pic/1766623389265.png',
              'weapon': {
                'level': 90,
                'resonLevel': 5,
                'weapon': {
                  'weaponName': '奇幻变奏',
                  'weaponStarLevel': 4,
                  'weaponIcon':
                      'https://web-static.kurobbs.com/adminConfig/29/weapon_icon/1716031270788.png',
                },
              },
              'skills': [
                {
                  'level': 10,
                  'skill': {
                    'name': '终末回环',
                    'type': '共鸣解放',
                    'iconUrl':
                        'https://web-static.kurobbs.com/adminConfig/36/role_skill_icon/1727419807157.png',
                  },
                },
                {
                  'level': 8,
                  'skill': {
                    'name': '真源构演',
                    'type': '常态攻击',
                    'iconUrl':
                        'https://web-static.kurobbs.com/adminConfig/36/role_skill_icon/1727419424791.png',
                  },
                },
              ],
              'attributes': [
                {
                  'attributeName': '生命',
                  'attributeValue': '36555',
                  'iconUrl':
                      'https://web-static.kurobbs.com/adminConfig/114/role_attribute_icon/1766625484466.png',
                },
                {
                  'attributeName': '攻击',
                  'attributeValue': '974',
                  'iconUrl':
                      'https://web-static.kurobbs.com/adminConfig/114/role_attribute_icon/1766625429754.png',
                },
                {
                  'attributeName': '暴击',
                  'attributeValue': '31.7%',
                  'iconUrl':
                      'https://web-static.kurobbs.com/adminConfig/114/role_attribute_icon/1766625901965.png',
                },
                {
                  'attributeName': '暴击伤害',
                  'attributeValue': '181.2%',
                  'iconUrl':
                      'https://web-static.kurobbs.com/adminConfig/114/role_attribute_icon/1766625791807.png',
                },
              ],
              'chains': [
                {
                  'order': 1,
                  'name': '不语者假想',
                  'unlocked': true,
                  'iconUrl':
                      'https://web-static.kurobbs.com/adminConfig/37/chain_icon/1727419281032.png',
                },
                {
                  'order': 2,
                  'name': '夜幕的赠予与拒绝',
                  'unlocked': false,
                  'iconUrl':
                      'https://web-static.kurobbs.com/adminConfig/37/chain_icon/1727419683445.png',
                },
              ],
              'echoes': [
                {
                  'level': 25,
                  'cost': 4,
                  'quality': 5,
                  'phantomProp': {
                    'name': '无归的谬误',
                    'iconUrl':
                        'https://web-static.kurobbs.com/adminConfig/30/phantom_icon/1727419782081.png',
                  },
                  'fetterDetail': {
                    'name': '隐世回光',
                    'num': 5,
                    'iconUrl':
                        'https://web-static.kurobbs.com/adminConfig/88/element_group_pic/1735783150223.png',
                  },
                  'mainProps': [
                    {
                      'attributeName': '治疗效果加成',
                      'attributeValue': '26.4%',
                      'iconUrl':
                          'https://web-static.kurobbs.com/adminConfig/66/phantom_attribute_icon_two/1786689737959.png',
                    },
                  ],
                  'subProps': [
                    {
                      'attributeName': '暴击',
                      'attributeValue': '10.5%',
                      'valid': true,
                    },
                    {
                      'attributeName': '重击伤害加成',
                      'attributeValue': '7.9%',
                      'valid': false,
                    },
                  ],
                },
                {
                  'level': 25,
                  'cost': 3,
                  'quality': 5,
                  'phantomProp': {
                    'name': '坚岩斗士',
                    'iconUrl':
                        'https://web-static.kurobbs.com/adminConfig/30/phantom_icon/1716031690504.png',
                  },
                  'fetterDetail': {'name': '隐世回光', 'num': 5},
                  'mainProps': [
                    {'attributeName': '共鸣效率', 'attributeValue': '32.0%'},
                  ],
                  'subProps': [
                    {
                      'attributeName': '共鸣效率',
                      'attributeValue': '8.4%',
                      'valid': true,
                    },
                  ],
                },
              ],
            },
          ]),
          'daily': unavailable('尚未同步'),
          'challenges': unavailable('尚未同步'),
          'gacha': unavailable('尚未同步'),
          'playTime': unavailable('尚未同步'),
        },
        {
          'key': 'waves:local%3A526781653:China:103242935',
          'playerId': '103242935',
          'serverId': 'China',
          'name': '以椿为鸣',
          'roles': unavailable('尚未同步'),
          'daily': available({
            'roleName': '以椿为鸣',
            'level': 80,
            'metrics': [
              {'id': 'energy', 'name': '结晶波片', 'current': 420, 'total': 240},
              {'id': 'liveness', 'name': '每日活跃', 'current': 100, 'total': 100},
            ],
          }),
          'challenges': unavailable('尚未同步'),
          'gacha': unavailable('尚未同步'),
          'playTime': unavailable('尚未同步'),
        },
        {
          'key': 'waves:player:103242935',
          'playerId': '103242935',
          'serverId': null,
          'name': '本地记录（未关联账号）',
          'roles': unavailable('尚未同步'),
          'daily': unavailable('尚未同步'),
          'challenges': available([
            {
              'mode': 'newTower',
              'capturedAt': '2026-12-21T19:46:46Z',
              'details': [
                {
                  'modeId': 1,
                  'score': 59269,
                  'passBoss': 4,
                  'bossCount': 5,
                  'rank': 7,
                  'teams': [
                    {'score': 3977},
                    {'score': 3520},
                  ],
                },
                {
                  'modeId': 0,
                  'score': 10823,
                  'passBoss': 4,
                  'bossCount': 4,
                  'teams': [
                    {'score': 10823},
                  ],
                },
              ],
            },
          ]),
          'gacha': available({
            'totalPulls': 724,
            'lastPullAt': '2026-12-22 19:32:04',
            'pools': [
              {
                'poolType': 1,
                'totalPulls': 499,
                'fiveStarCount': 9,
                'fourStarCount': 65,
              },
            ],
            'records': [
              {
                'poolType': 1,
                'resourceId': 1409,
                'quality': 5,
                'name': '卡提希娅',
                'count': 1,
                'time': '2026-12-22 09:54:28',
              },
              {
                'poolType': 2,
                'resourceId': 21050043,
                'quality': 4,
                'name': '源能佩枪',
                'count': 1,
                'time': '2026-12-20 09:54:28',
              },
            ],
          }),
          'playTime': available({
            'sessionCount': 43,
            'totalSeconds': 42497,
            'firstSessionAt': '2026-11-22T10:11:28.141',
            'lastSessionAt': '2026-12-31T19:17:50.422',
          }),
        },
        {
          'key': 'waves:player:103050791',
          'playerId': '103050791',
          'serverId': null,
          'name': '本地记录（未关联账号）',
          'roles': unavailable('尚未同步'),
          'daily': unavailable('尚未同步'),
          'challenges': unavailable('尚未同步'),
          'gacha': unavailable('尚未同步'),
          'playTime': available({
            'sessionCount': 9,
            'totalSeconds': 2323,
            'firstSessionAt': '2026-11-22T10:07:38',
            'lastSessionAt': '2026-12-26T21:00:39',
          }),
        },
      ],
    },
  ],
};

void main() {
  group('snapshot_summary', () {
    test('daily keeps provided values and progress without inventing zeros', () {
      final daily = readDaily({
        'metrics': [
          {'id': 'energy', 'name': '结晶波片', 'current': 420, 'total': 240},
          {'id': 'weekly', 'name': '周本已完成', 'current': null, 'total': 3},
        ],
      });
      expect(daily.find('energy')!.current, 420);
      expect(daily.find('energy')!.total, 240);
      expect(progressFraction(420, 240), 1.0);
      expect(daily.find('weekly')!.current, isNull);
    });

    test('gacha aggregates records when totalPulls is absent and counts gold', () {
      final gacha = readGacha({
        'records': [
          {
            'poolType': 1,
            'quality': 5,
            'name': '卡提希娅',
            'count': 1,
            'time': '2026-12-22 09:54:28',
          },
          {
            'poolType': 1,
            'quality': 4,
            'name': '测试',
            'count': 1,
            'time': '2026-12-23 09:54:28',
          },
        ],
      });
      expect(gacha!.totalPulls, 2);
      expect(gacha.goldCount, 1);
      expect(gacha.pools.single.name, '角色活动');
      expect(gacha.pools.single.pulls, 2);
      expect(gacha.fiveStarRecords.single.name, '卡提希娅');
    });

    test('gacha keeps desktop pity pull counts, UP/off-banner flags and current pity', () {
      final gacha = readGacha({
        'totalPulls': 7,
        'pools': [
          {'poolType': 1, 'totalPulls': 5, 'fiveStarCount': 2, 'fourStarCount': 0, 'currentPity': 4},
        ],
        'records': [
          {'poolType': 1, 'quality': 3, 'name': '垫抽1', 'count': 1, 'time': '2026-12-23 10:00:04'},
          {'poolType': 1, 'quality': 3, 'name': '垫抽2', 'count': 1, 'time': '2026-12-23 10:00:03'},
          {'poolType': 1, 'quality': 3, 'name': '垫抽3', 'count': 1, 'time': '2026-12-23 10:00:02'},
          {'poolType': 1, 'quality': 3, 'name': '垫抽4', 'count': 1, 'time': '2026-12-23 10:00:01'},
          {'poolType': 1, 'quality': 5, 'name': '卡卡罗', 'count': 1, 'time': '2026-12-23 10:00:00', 'pulls': 12, 'isOffBanner': true},
          {'poolType': 1, 'quality': 5, 'name': '心', 'count': 1, 'time': '2026-12-22 09:00:00', 'pulls': 65, 'isOffBanner': false},
          {'poolType': 4, 'quality': 5, 'name': '常驻武器', 'count': 1, 'time': '2026-12-21 09:00:00'},
        ],
      })!;
      expect(gacha.fiveStarRecords, hasLength(3));
      expect(gacha.fiveStarRecords[0].pulls, 12);
      expect(gacha.fiveStarRecords[0].offBanner, isTrue);
      expect(gacha.fiveStarRecords[1].pulls, 65);
      expect(gacha.fiveStarRecords[1].offBanner, isFalse);
      expect(gacha.fiveStarRecords[2].pulls, isNull);
      expect(gacha.fiveStarRecords[2].offBanner, isNull);
      expect(gacha.pools.first.currentPity, 4);
    });

    test('challenges summarize tower stars, slash score, and matrix modes', () {
      final tower = readChallenges(
        available([
          {
            'mode': 'tower',
            'details': {
              'difficultyList': [
                {
                  'difficultyName': '深境区',
                  'towerAreaList': [
                    {'areaName': '试验塔', 'star': 9, 'maxStar': 12},
                  ],
                },
              ],
            },
          },
          {
            'mode': 'slash',
            'details': {
              'difficultyList': [
                {'difficulty': 1, 'allScore': 3200},
                {'difficulty': 2, 'allScore': 1500},
              ],
            },
          },
          {
            'mode': 'newTower',
            'details': [
              {'modeId': 1, 'score': 59269, 'passBoss': 4, 'bossCount': 5},
              {'modeId': 0, 'score': 10823, 'passBoss': 4, 'bossCount': 4},
            ],
          },
        ]),
      );
      expect(tower.modes.map((m) => m.label), [
        '逆境深塔',
        '冥歌海墟',
        '终焉矩阵 · 奇点扩张',
        '终焉矩阵 · 稳态协议',
      ]);
      expect(tower.modes.first.headline, '9 / 12 星');
      expect(tower.modes[1].headline, '3200');
      expect(tower.modes[2].progress, .8);
      expect(tower.modes[3].label, contains('稳态协议'));
    });

    test('play time formats hours and minutes without rounding hours up', () {
      final play = readPlayTime({
        'sessionCount': 43,
        'totalSeconds': 42497,
        'firstSessionAt': '2026-11-22T10:11:28.141',
        'lastSessionAt': '2026-12-31T19:17:50.422',
      });
      expect(play!.durationText, '11 小时 48 分钟');
      expect(readPlayTime({'sessionCount': 1, 'totalSeconds': 40})!.durationText, '1 分钟');
      expect(readPlayTime({'sessionCount': 0, 'totalSeconds': 0})!.durationText, '0 分钟');
    });
  });

  group('account normalization', () {
    test('old split waves snapshot presents one merged choice and hides duplicates', () async {
      final state = AppState()
        ..initialized = true
        ..snapshot = splitWavesSnapshot()
        ..selectedGameId = 'waves'
        ..selectedAccountId = 'waves:15714568:103242935';
      addTearDown(state.dispose);
      expect(state.accounts, hasLength(4));
      expect(
        state.accountChoices.where((a) => a['playerId'] == '103242935'),
        hasLength(1),
      );
      // 103050791 is another unlinked player with only local playtime; kept as its own choice.
      expect(state.accountChoices, hasLength(2));
      expect(state.selectedChoiceKey, 'waves:15714568:103242935');
      final merged = state.effectiveAccount!;
      expect(merged['name'], '以椿为鸣');
      expect(merged['serverId'], 'China');
      expect((merged['roles'] as Map)['status'], 'available');
      expect((merged['daily'] as Map)['status'], 'available');
      expect((merged['gacha'] as Map)['status'], 'available');
      expect((merged['challenges'] as Map)['status'], 'available');
      expect((merged['playTime'] as Map)['status'], 'available');
      expect(state.roles, hasLength(1));
      expect(state.roles.single['name'], '守岸人');
      // Another player's playtime must not leak into the selected account.
      expect(
        (merged['playTime'] as Map)['data']['totalSeconds'],
        42497,
      );
    });

    test('multiple waves library accounts for the same UID stay isolated', () {
      final state = AppState()
        ..initialized = true
        ..snapshot = {
          'games': [
            {
              'id': 'waves',
              'name': '鸣潮',
              'accounts': [
                {
                  'key': 'waves:owner-a:103242935',
                  'playerId': '103242935',
                  'serverId': null,
                  'name': '甲',
                  'roles': available([
                    {'id': '1', 'name': '甲角色'},
                  ]),
                  'daily': unavailable('尚未同步'),
                },
                {
                  'key': 'waves:owner-b:103242935',
                  'playerId': '103242935',
                  'serverId': null,
                  'name': '乙',
                  'roles': available([
                    {'id': '2', 'name': '乙角色'},
                  ]),
                  'daily': unavailable('尚未同步'),
                },
                {
                  'key': 'waves:player:103242935',
                  'playerId': '103242935',
                  'serverId': null,
                  'name': '本地记录（未关联账号）',
                  'roles': unavailable('尚未同步'),
                  'playTime': available({
                    'sessionCount': 1,
                    'totalSeconds': 60,
                    'firstSessionAt': '',
                    'lastSessionAt': '',
                  }),
                },
              ],
            },
          ],
        }
        ..selectedGameId = 'waves'
        ..selectedAccountId = 'waves:owner-a:103242935';
      addTearDown(state.dispose);
      expect(state.accountChoices, hasLength(3));
      expect(state.effectiveAccount!['roles'], same(state.accounts[0]['roles']));
      expect(state.effectiveAccount!['daily'], same(state.accounts[0]['daily']));
      expect(state.effectiveAccount!['playTime'], isNull);
      expect(state.selectedChoiceKey, 'waves:owner-a:103242935');
    });
  });

  group('mobile UI', () {
    testWidgets(
      'overview shows daily, gacha, challenge and playtime summaries from merged account',
      (tester) async {
        tester.view.physicalSize = const Size(390, 844);
        tester.view.devicePixelRatio = 1;
        addTearDown(tester.view.resetPhysicalSize);
        addTearDown(tester.view.resetDevicePixelRatio);
        final state = AppState()
          ..initialized = true
          ..snapshot = splitWavesSnapshot()
          ..selectedGameId = 'waves'
          ..selectedAccountId = 'waves:15714568:103242935';
        addTearDown(state.dispose);
        await tester.pumpWidget(
          MaterialApp(
            home: Scaffold(body: OverviewScreen(state: state, navigate: (_) {})),
          ),
        );
        await tester.pumpAndSettle();
        expect(find.text('今日数据'), findsOneWidget);
        expect(find.text('抽卡记录'), findsOneWidget);
        expect(find.text('挑战进度'), findsOneWidget);
        expect(find.text('游玩时长'), findsOneWidget);
        expect(find.textContaining('结晶波片 420/240'), findsOneWidget);
        expect(find.textContaining('724 抽'), findsOneWidget);
        expect(find.textContaining('59269'), findsOneWidget);
        expect(find.textContaining('11 小时 48 分钟'), findsOneWidget);
        expect(tester.takeException(), isNull);
      },
    );

    testWidgets(
      'account selector shows one card and opens bottom sheet with deduplicated choices',
      (tester) async {
        tester.view.physicalSize = const Size(390, 844);
        tester.view.devicePixelRatio = 1;
        addTearDown(tester.view.resetPhysicalSize);
        addTearDown(tester.view.resetDevicePixelRatio);
        final state = AppState()
          ..initialized = true
          ..snapshot = splitWavesSnapshot()
          ..selectedGameId = 'waves'
          ..selectedAccountId = 'waves:15714568:103242935';
        addTearDown(state.dispose);
        await tester.pumpWidget(
          MaterialApp(
            home: Scaffold(body: OverviewScreen(state: state, navigate: (_) {})),
          ),
        );
        await tester.pumpAndSettle();
        expect(find.byType(DropdownButtonFormField<String>), findsNothing);
        expect(find.text('以椿为鸣'), findsWidgets);
        await tester.tap(find.byKey(const ValueKey('account-picker')));
        await tester.pumpAndSettle();
        expect(find.text('选择账号'), findsWidgets);
        expect(find.text('鸣潮 · 2 个账号'), findsOneWidget);
        expect(find.textContaining('本地记录（未关联账号）'), findsNothing);
        expect(find.textContaining('已同步 5/5 项'), findsOneWidget);
        expect(find.textContaining('已同步 1/5 项'), findsOneWidget);
        expect(
          find.descendant(
            of: find.byKey(const ValueKey('account-choice-waves:15714568:103242935')),
            matching: find.text('以椿为鸣'),
          ),
          findsOneWidget,
        );
        expect(tester.takeException(), isNull);
      },
    );

    testWidgets(
      'waves role detail renders one-page profile with portrait, weapon, echo and attribute art',
      (tester) async {
        tester.view.physicalSize = const Size(390, 844);
        tester.view.devicePixelRatio = 1;
        addTearDown(tester.view.resetPhysicalSize);
        addTearDown(tester.view.resetDevicePixelRatio);
        final role = splitWavesSnapshot()['games'][0]['accounts'][0]['roles']['data'][0]
            as Map<String, dynamic>;
        await tester.pumpWidget(
          MaterialApp(
            home: RoleDetailScreen(
              role: role,
              isPunish: false,
              capturedAt: '2027-01-01T10:40:00Z',
              sourceNote: '角色列表与详情来自不同缓存时间',
            ),
          ),
        );
        await tester.pumpAndSettle();
        expect(find.text('守岸人'), findsOneWidget);
        expect(find.textContaining('Lv.'), findsWidgets);
        expect(find.text('衍射'), findsOneWidget);
        expect(find.text('当前武器'), findsOneWidget);
        expect(find.text('奇幻变奏'), findsOneWidget);
        expect(find.text('技能等级'), findsOneWidget);
        expect(find.text('共鸣链'), findsOneWidget);
        expect(find.text('1 / 2 已激活'), findsOneWidget);
        expect(find.text('声骸配置'), findsOneWidget);
        expect(find.text('无归的谬误'), findsOneWidget);
        expect(find.text('坚岩斗士'), findsOneWidget);
        expect(find.text('属性面板'), findsOneWidget);
        expect(find.text('4 项'), findsOneWidget);
        expect(find.text('36555'), findsWidgets);
        expect(find.text('区块最近更新 1月1日 18:40'), findsOneWidget);
        expect(find.text('角色列表与详情来自不同缓存时间'), findsOneWidget);
        final images = tester.widgetList<Image>(find.byType(Image));
        final urls = <String>[];
        for (final image in images) {
          final provider = image.image;
          if (provider is ResizeImage) {
            urls.add((provider.imageProvider as NetworkImage).url);
          } else if (provider is NetworkImage) {
            urls.add(provider.url);
          }
        }
        expect(
          urls,
          containsAll([
            'https://web-static.kurobbs.com/adminConfig/27/role_pic/1766623389265.png',
            'https://web-static.kurobbs.com/adminConfig/29/weapon_icon/1716031270788.png',
            'https://web-static.kurobbs.com/adminConfig/30/phantom_icon/1727419782081.png',
            'https://web-static.kurobbs.com/adminConfig/114/role_attribute_icon/1766625901965.png',
          ]),
        );
        expect(find.textContaining('https://'), findsNothing);
        expect(tester.takeException(), isNull);
      },
    );

    testWidgets('large role artwork is anchored to bottom-right corner of hero card', (tester) async {
      tester.view.physicalSize = const Size(390, 844);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      final role = {
        'id': '1505',
        'name': '守岸人',
        'level': 90,
        'rarity': 5,
        'element': '衍射',
        'attributeId': 5,
        'picUrl': 'https://web-static.kurobbs.com/adminConfig/27/role_pic/1766623389265.png',
        'iconUrl': 'https://web-static.kurobbs.com/adminConfig/27/role_icon/1727419309663.png',
        'attributes': [
          {'attributeName': '生命', 'attributeValue': '36555'},
          {'attributeName': '攻击', 'attributeValue': '974'},
        ],
      };
      await tester.pumpWidget(
        MaterialApp(
          home: Scaffold(
            body: SingleChildScrollView(
              child: Padding(padding: const EdgeInsets.all(16), child: WavesRoleProfile(role: role)),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();
      final cardRect = tester.getRect(find.byKey(const ValueKey('role-profile-hero')));
      final artFinder = find.byKey(const ValueKey('role-hero-artwork'));
      expect(artFinder, findsOneWidget);
      final artRect = tester.getRect(artFinder);
      expect(artRect.bottom, closeTo(cardRect.bottom, 2.0));
      expect(artRect.right, closeTo(cardRect.right, 2.0));
      // 画布盒按 1029:720 锁定比例（Image 在盒内同样 bottomRight 对齐）；测试环境无法访问网络，
      // 真实图片加载效果由真机截图验收。
      expect(artRect.width / artRect.height, closeTo(1029 / 720, 0.01));
      // 人物画幅宽度占卡片宽度一半左右（0.88 高度 * 1029/720 比例 ≈ 0.55 卡片宽度），确保是大幅立绘。
      expect(artRect.width, greaterThan(cardRect.width * 0.4));
      // 左侧属性数字完全处于卡片左侧区域，不与人物主体重叠。
      final heroStat = find.descendant(of: find.byKey(const ValueKey('role-profile-hero')), matching: find.text('36555'));
      expect(tester.getRect(heroStat).right, lessThan(cardRect.right - artRect.width * 0.55));
      expect(tester.takeException(), isNull);
    });

    testWidgets('gacha sheet shows pull counts and UP/off-banner labels', (tester) async {
      tester.view.physicalSize = const Size(390, 1400);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      final state = AppState()
        ..initialized = true
        ..snapshot = {
          'generatedAt': '2026-12-31T08:00:00Z',
          'games': [
            {
              'id': 'waves',
              'name': '鸣潮',
              'accounts': [
                {
                  'key': 'waves:15714568:103242935',
                  'playerId': '103242935',
                  'serverId': null,
                  'name': '测试',
                  'roles': {'status': 'available', 'data': [], 'capturedAt': '2026-12-31T08:00:00Z'},
                  'daily': {'status': 'unavailable', 'data': null},
                  'challenges': {'status': 'unavailable', 'data': null},
                  'playTime': {'status': 'unavailable', 'data': null},
                  'gacha': available({
                    'totalPulls': 20,
                    'pools': [
                      {'poolType': 1, 'totalPulls': 20, 'fiveStarCount': 2, 'fourStarCount': 3, 'currentPity': 7},
                    ],
                    'records': [
                      {'poolType': 1, 'quality': 5, 'name': '卡卡罗', 'count': 1, 'time': '2026-12-23 10:00:00', 'pulls': 12, 'isOffBanner': true},
                      {'poolType': 1, 'quality': 5, 'name': '守岸人', 'count': 1, 'time': '2026-12-20 09:00:00', 'pulls': 65, 'isOffBanner': false},
                    ],
                  }),
                },
              ],
            },
          ],
        }
        ..selectedGameId = 'waves'
        ..selectedAccountId = 'waves:15714568:103242935';
      addTearDown(state.dispose);
      await tester.pumpWidget(MaterialApp(home: Scaffold(body: OverviewScreen(state: state, navigate: (_) {}))));
      await tester.pumpAndSettle();
      await tester.ensureVisible(find.text('抽卡记录').first);
      await tester.pumpAndSettle();
      await tester.tap(find.text('抽卡记录').first);
      await tester.pumpAndSettle();
      expect(find.text('12 抽'), findsOneWidget);
      expect(find.text('65 抽'), findsOneWidget);
      expect(find.text('已垫 7 抽'), findsOneWidget);
      expect(find.text('歪'), findsWidgets);
      expect(find.text('UP'), findsWidgets);
      expect(tester.takeException(), isNull);
    });
  });
}
