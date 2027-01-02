// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:mckuro_companion/app_state.dart';
import 'package:mckuro_companion/main.dart';
import 'package:mckuro_companion/models/app_models.dart';
import 'package:mckuro_companion/screens/roles_screen.dart';

class UiState extends AppState {
  UiState() {
    initialized = true;
  }
  String? pairedHost;
  int? pairedPort;
  String? pairedCode;
  String? question;
  AppSettings? savedSettings;

  @override
  Future<void> pair({
    required String host,
    required int port,
    required String code,
  }) async {
    pairedHost = host;
    pairedPort = port;
    pairedCode = code;
  }

  @override
  Future<void> saveSettings(AppSettings value) async {
    savedSettings = value;
    settings = value;
    notifyListeners();
  }

  @override
  Future<void> sendMessage(String text) async {
    question = text;
    messages.add(ChatMessage(role: 'user', content: text));
    messages.add(
      const ChatMessage(role: 'assistant', content: '**已读取问题**\n请先同步角色数据。'),
    );
    notifyListeners();
  }
}

Map<String, dynamic> section(Object? data) => {
  'status': data == null ? 'unavailable' : 'available',
  'source': 'desktop-cache',
  'capturedAt': data == null ? null : '2026-12-30T10:00:00Z',
  'reason': data == null ? '桌面端尚未缓存这项数据' : null,
  'data': data,
};

Map<String, dynamic> snapshot() => {
  'schemaVersion': 1,
  'generatedAt': '2026-12-31T08:00:00Z',
  'games': [
    {
      'id': 'waves',
      'name': '鸣潮',
      'accounts': [
        {
          'key': 'waves:10001',
          'playerId': '10001',
          'serverId': null,
          'name': '测试漂泊者',
          'roles': section([
            {
              'id': '1501',
              'name': '测试共鸣者',
              'level': 70,
              'rarity': 5,
              'element': '衍射',
              'iconUrl': null,
              'weapon': {'name': '测试武器', 'level': 60},
              'skills': [
                {'name': '测试技能', 'level': 4},
              ],
              'echoes': null,
              'attributes': null,
              'chains': null,
              'details': null,
            },
          ]),
          'daily': section(null),
          'challenges': section(null),
          'gacha': section({'totalPulls': 0, 'records': []}),
          'playTime': section(null),
        },
      ],
    },
  ],
};

void main() {
  Future<void> mount(WidgetTester tester, UiState state) async {
    tester.view.physicalSize = const Size(390, 844);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);
    addTearDown(state.dispose);
    await tester.pumpWidget(McKuroApp(state: state));
    await tester.pumpAndSettle();
  }

  testWidgets('desktop approval is separate from snapshot pairing', (
    tester,
  ) async {
    final state = UiState();
    await mount(tester, state);
    await tester.tap(find.text('开始配对'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('授权电脑登录'));
    await tester.pumpAndSettle();
    expect(find.text('库街区登录'), findsOneWidget);
    expect(find.text('六位配对码'), findsNothing);
    await tester.pageBack();
    await tester.pumpAndSettle();
    expect(find.text('授权电脑登录'), findsOneWidget);
    expect(state.pairedCode, isNull);
  });

  testWidgets(
    'unpaired flow has no account login and navigates to LAN pairing',
    (tester) async {
      final state = UiState();
      await mount(tester, state);
      expect(find.text('开始配对'), findsOneWidget);
      expect(find.text('库街区登录'), findsNothing);
      await tester.tap(find.text('开始配对'));
      await tester.pumpAndSettle();
      expect(find.text('附近的桌面'), findsOneWidget);
      final host = find.widgetWithText(TextFormField, '桌面 IP 地址');
      await tester.ensureVisible(host);
      await tester.enterText(host, '192.168.1.50');
      final code = find.widgetWithText(TextFormField, '六位配对码');
      await tester.enterText(code, '123456');
      await tester.testTextInput.receiveAction(TextInputAction.done);
      final button = find.text('配对并同步');
      await tester.ensureVisible(button);
      await tester.tap(button);
      await tester.pumpAndSettle();
      expect(state.pairedHost, '192.168.1.50');
      expect(state.pairedPort, 24680);
      expect(state.pairedCode, '123456');
      expect(tester.takeException(), isNull);
    },
  );

  testWidgets('cached role details remain separate from missing data', (
    tester,
  ) async {
    final state = UiState()
      ..snapshot = snapshot()
      ..selectedGameId = 'waves'
      ..selectedAccountId = 'waves:10001';
    (state.selectedAccount!['roles'] as Map<String, dynamic>)['reason'] =
        '角色列表与详情来自不同缓存时间，详情可能早于区块最近更新';
    await mount(tester, state);
    await tester.tap(find.text('角色').last);
    await tester.pumpAndSettle();
    expect(find.text('测试共鸣者'), findsOneWidget);
    await tester.ensureVisible(find.text('测试共鸣者'));
    await tester.tap(find.text('测试共鸣者'));
    await tester.pumpAndSettle();
    expect(find.text('角色档案'), findsOneWidget);
    expect(find.textContaining('区块最近更新 '), findsOneWidget);
    expect(find.text('角色列表与详情来自不同缓存时间，详情可能早于区块最近更新'), findsOneWidget);
    final weapon = find.text('测试武器');
    await tester.scrollUntilVisible(weapon, 300);
    expect(weapon, findsOneWidget);
    expect(find.text('60'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  testWidgets('PGR groups gear once and keeps zero stats on a narrow screen', (
    tester,
  ) async {
    tester.view.physicalSize = const Size(320, 720);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);
    const name = '超长名称测试 · 北境的回响与暗夜之光';
    const weapon = {
      'weapon': {'name': name},
      'overRunLevel': 0,
      'resonanceList': [
        {'name': '死线计时'},
        {'name': '光耀余晖'},
      ],
    };
    await tester.pumpWidget(
      const MaterialApp(
        home: RoleDetailScreen(
          isPunish: true,
          role: {
            'id': '11',
            'name': '深痕',
            'level': 80,
            'element': '物理',
            'weapon': weapon,
            'echoes': null,
            'skills': null,
            'details': {
              'body': {'grade': 'SS', 'fightAbility': 8120, 'career': '进攻型'},
              'weaponInfo': weapon,
              'chipSuitList': [
                {'name': '列文虎克', 'num': 4},
                {'name': '达尔文', 'num': 2},
              ],
              'partner': {
                'partner': {'name': '辅助机示例'},
                'level': 30,
              },
            },
          },
          capturedAt: '2026-12-31T08:00:00Z',
        ),
      ),
    );
    expect(find.text('战力 8120'), findsOneWidget);
    expect(find.text('SS'), findsOneWidget);
    await tester.scrollUntilVisible(find.text('辅助机示例'), 190);
    for (final label in [
      name,
      '谐振等级 0',
      '死线计时',
      '列文虎克 × 4',
      '达尔文 × 2',
      '辅助机示例',
    ]) {
      expect(find.text(label), findsOneWidget);
    }
    expect(find.text('声骸'), findsNothing);
    expect(find.text('未提供'), findsNothing);
    expect(tester.takeException(), isNull);
  });

  testWidgets(
    'PGR roster-only frame keeps its own metadata and explains missing gear',
    (tester) async {
      await tester.pumpWidget(
        const MaterialApp(
          home: RoleDetailScreen(
            isPunish: true,
            role: {
              'id': '22',
              'name': '鸦羽',
              'details': {'grade': 'S', 'fightAbility': 0},
            },
            capturedAt: '2026-12-31T08:00:00Z',
          ),
        ),
      );
      expect(find.text('战力 0'), findsOneWidget);
      expect(find.textContaining('暂无装备明细'), findsOneWidget);
      expect(find.text('武器'), findsNothing);
      expect(tester.takeException(), isNull);
    },
  );

  testWidgets('configured assistant submits input and renders model answer', (
    tester,
  ) async {
    tester.platformDispatcher.accessibilityFeaturesTestValue =
        const FakeAccessibilityFeatures(disableAnimations: true);
    addTearDown(tester.platformDispatcher.clearAccessibilityFeaturesTestValue);
    final state = UiState()
      ..settings = const AppSettings(
        baseUrl: 'https://model.example/v1',
        model: 'test-model',
      );
    await mount(tester, state);
    await tester.tap(find.text('养成助手').last);
    await tester.pumpAndSettle();
    expect(find.text('通用咨询 · 尚未授权读取个人数据'), findsOneWidget);
    final input = find.widgetWithText(TextField, '说说你的养成目标');
    await tester.enterText(input, '请分析养成优先级');
    await tester.tap(find.byTooltip('发送消息'));
    await tester.pumpAndSettle();
    expect(state.question, '请分析养成优先级');
    expect(find.text('你'), findsOneWidget);
    expect(find.textContaining('已读取问题', findRichText: true), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  testWidgets('settings cannot claim a save while an answer is in progress', (
    tester,
  ) async {
    final state = UiState()..chatting = true;
    await mount(tester, state);
    await tester.tap(find.text('连接').last);
    await tester.pumpAndSettle();
    await tester.scrollUntilVisible(
      find.text('保存服务配置'),
      500,
      scrollable: find.byType(Scrollable).first,
    );
    final button = tester.widget<FilledButton>(
      find.widgetWithText(FilledButton, '保存服务配置'),
    );
    expect(button.onPressed, isNull);
    expect(state.savedSettings, isNull);
    expect(find.text('服务配置已保存'), findsNothing);
    expect(tester.takeException(), isNull);
  });

  testWidgets('small screen and enlarged text preserve reachable navigation', (
    tester,
  ) async {
    final state = UiState();
    await mount(tester, state);
    tester.view.physicalSize = const Size(320, 640);
    tester.platformDispatcher.textScaleFactorTestValue = 1.3;
    addTearDown(tester.platformDispatcher.clearTextScaleFactorTestValue);
    await tester.pumpAndSettle();
    await tester.tap(find.text('连接').last);
    await tester.pumpAndSettle();
    expect(find.text('连接你的\n养成工作台'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  testWidgets(
    'search provider uses bottom-sheet cards instead of a native dropdown',
    (tester) async {
      final state = UiState();
      await mount(tester, state);
      expect(find.byType(DropdownButtonFormField<String>), findsNothing);
      await tester.tap(find.text('连接').last);
      await tester.pumpAndSettle();
      expect(find.byType(DropdownButtonFormField<String>), findsNothing);
      await tester.scrollUntilVisible(
        find.byKey(const ValueKey('search-provider-picker')),
        400,
        scrollable: find.byType(Scrollable).first,
      );
      await tester.ensureVisible(find.byKey(const ValueKey('search-provider-picker')));
      await tester.pumpAndSettle();
      expect(find.text('Brave Search'), findsOneWidget);
      await tester.tap(find.byKey(const ValueKey('search-provider-picker')));
      await tester.pumpAndSettle();
      expect(find.text('搜索服务'), findsWidgets);
      expect(find.text('Tavily'), findsOneWidget);
      expect(find.text('Brave Search'), findsWidgets);
      expect(
        find.byWidgetPredicate(
          (w) => w is PopupMenuItem || w is DropdownMenuItem,
        ),
        findsNothing,
      );
      await tester.tap(find.byKey(const ValueKey('search-provider-choice-1')));
      await tester.pumpAndSettle();
      expect(find.byKey(const ValueKey('search-provider-picker')), findsOneWidget);
      expect(find.text('Tavily'), findsOneWidget);
      expect(tester.takeException(), isNull);
    },
  );
}
