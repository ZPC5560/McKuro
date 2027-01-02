// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:url_launcher/url_launcher.dart';
import '../app_state.dart';
import '../services/game_images.dart';
import '../services/mcguide.dart';
import '../widgets/companion_widgets.dart';
import '../widgets/game_art.dart';
import '../widgets/selection_sheet.dart';

void openWavesGuide(BuildContext context, AppState state, {String? roleName}) {
  Navigator.of(context).push(
    PageRouteBuilder<void>(
      transitionDuration: motionDuration(context),
      reverseTransitionDuration: motionDuration(context, 180),
      pageBuilder: (_, _, _) => _GuideScreen(app: state, roleName: roleName),
      transitionsBuilder: (_, animation, _, child) =>
          FadeTransition(opacity: animation, child: child),
    ),
  );
}

class _GuideScreen extends StatefulWidget {
  const _GuideScreen({required this.app, required this.roleName});
  final AppState app;
  final String? roleName;

  @override
  State<_GuideScreen> createState() => _GuideScreenState();
}

class _GuideScreenState extends State<_GuideScreen> {
  late Future<void> _loading;
  late List<GuideRole> _roles;
  List<GuideArticle> _articles = [];
  List<GuidePlan> _plans = [];
  int _mode = 0;
  String _search = '';

  @override
  void initState() {
    super.initState();
    _loading = _load();
  }

  Future<void> _load({GuideArticle? article, bool refresh = false}) async {
    final api = widget.app.guides;
    _mode = 0;
    if (article != null) {
      _plans = await api.plans(article);
      return;
    }
    _roles = await api.catalogue(refresh: refresh);
    final role = _roles.where((r) => r.name == widget.roleName).firstOrNull;
    if (role == null) return;
    _articles = await api.articles(role);
    if (_articles.isNotEmpty) _plans = await api.plans(_articles.first);
  }

  void _refresh() => setState(() {
    _search = '';
    _articles = [];
    _plans = [];
    _loading = _load(refresh: true);
  });

  @override
  Widget build(BuildContext context) => FutureBuilder<void>(
    future: _loading,
    builder: (context, snapshot) {
      final ready = snapshot.connectionState == ConnectionState.done;
      return Scaffold(
        appBar: AppBar(
          title: Text(
            widget.roleName ?? '鸣潮攻略站',
            style: const TextStyle(fontSize: 17),
          ),
          actions: [
            PressScale(
              child: IconButton(
                tooltip: '刷新攻略',
                onPressed: ready ? _refresh : null,
                icon: const Icon(Icons.refresh_rounded),
              ),
            ),
          ],
        ),
        body: SafeArea(
          child: AnimatedSwitcher(
            duration: motionDuration(context, 180),
            child: !ready
                ? const Center(child: CircularProgressIndicator())
                : snapshot.hasError ||
                      (widget.roleName != null && _plans.isEmpty)
                ? ListView(
                    padding: const EdgeInsets.all(20),
                    children: [
                      EmptyPanel(
                        icon: Icons.menu_book_rounded,
                        title: snapshot.hasError ? '攻略暂时无法读取' : '暂无对应攻略',
                        description: snapshot.hasError
                            ? '请检查网络后重试。不会用其他角色的方案代替。'
                            : '攻略站尚未收录该角色或形态的简体中文攻略。',
                        action: ActionButton(
                          label: '重新获取',
                          icon: Icons.refresh_rounded,
                          onPressed: _refresh,
                        ),
                      ),
                    ],
                  )
                : widget.roleName == null
                ? _catalogue(context)
                : _article(context),
          ),
        ),
      );
    },
  );

  Widget _catalogue(BuildContext context) {
    final shown = _roles.where((r) => r.name.contains(_search)).toList();
    final scale = MediaQuery.textScalerOf(context).scale(14);
    return CustomScrollView(
      keyboardDismissBehavior: ScrollViewKeyboardDismissBehavior.onDrag,
      slivers: [
        SliverPadding(
          padding: const EdgeInsets.fromLTRB(20, 8, 20, 0),
          sliver: SliverList.list(
            children: [
              SectionHeading(
                title: '选择共鸣者',
                caption: '共 ${_roles.length} 个角色与形态 · 搜索在手机完成',
              ),
              TextField(
                style: const TextStyle(fontSize: 16),
                decoration: const InputDecoration(
                  hintText: '输入角色名或漂泊者属性',
                  prefixIcon: Icon(Icons.search_rounded),
                ),
                onChanged: (value) => setState(() => _search = value.trim()),
              ),
              const SizedBox(height: 14),
              const Text(
                '从官方站点加载公开图片和攻略，队伍匹配在手机完成。',
                style: TextStyle(color: mutedInk, fontSize: 13),
              ),
              const SizedBox(height: 18),
              if (shown.isEmpty) const Text('没有找到对应角色'),
            ],
          ),
        ),
        SliverPadding(
          padding: const EdgeInsets.fromLTRB(18, 0, 18, 28),
          sliver: SliverGrid.builder(
            itemCount: shown.length,
            gridDelegate: SliverGridDelegateWithFixedCrossAxisCount(
              crossAxisCount:
                  ((MediaQuery.sizeOf(context).width - 26) / (scale * 7.6))
                      .floor()
                      .clamp(1, 6),
              mainAxisExtent: 102 + 2.6 * scale,
              crossAxisSpacing: 10,
              mainAxisSpacing: 10,
            ),
            itemBuilder: (context, i) {
              final role = shown[i];
              return SurfaceCard(
                padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 9),
                onTap: () =>
                    openWavesGuide(context, widget.app, roleName: role.name),
                child: Center(
                  child: NamedArt(
                    kind: ArtKind.role,
                    name: role.name,
                    url: role.portrait,
                    size: 76,
                  ),
                ),
              );
            },
          ),
        ),
      ],
    );
  }

  Future<void> _source(GuideArticle article) async {
    final messenger = ScaffoldMessenger.of(context);
    try {
      if (await launchUrl(
        article.source,
        mode: LaunchMode.externalApplication,
      )) {
        return;
      }
    } on Exception {
      // The device may have no external browser.
    }
    if (mounted) {
      messenger.showSnackBar(const SnackBar(content: Text('无法打开攻略原文')));
    }
  }

  Future<void> _chooseArticle(GuideArticle article) async {
    final next = await showAppSelectionSheet<GuideArticle>(
      context,
      title: '切换攻略',
      subtitle: '${article.role.name} · 共 ${_articles.length} 篇攻略',
      selected: article,
      keyPrefix: 'guide-article',
      footer: '按攻略站点赞数排序；切换后会重新读取对应文章与推荐方案。',
      options: [
        for (final entry in _articles)
          SelectionOption<GuideArticle>(
            value: entry,
            title: entry.title,
            subtitle: [
              if (entry.author != null && entry.author!.isNotEmpty) entry.author!,
              if (entry.updated != null)
                '${entry.updated!.year}年${entry.updated!.month}月${entry.updated!.day}日',
            ].join(' · '),
            icon: Icons.menu_book_rounded,
          ),
      ],
    );
    if (!mounted || next == null || next == article) return;
    setState(() {
      _loading = _load(article: next);
    });
  }

  Widget _article(BuildContext context) {
    final plan = _plans[_mode];
    final article = plan.article;
    final date = article.updated;
    return ListView(
      padding: const EdgeInsets.fromLTRB(18, 4, 18, 32),
      children: [
        Row(
          children: [
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    article.title,
                    style: Theme.of(context).textTheme.titleLarge,
                  ),
                  const SizedBox(height: 6),
                  Text(
                    [
                      '鸣潮攻略站',
                      if (article.author != null) article.author!,
                      if (date != null)
                        '${date.year}年${date.month}月${date.day}日',
                    ].join(' · '),
                    style: Theme.of(context).textTheme.bodySmall,
                  ),
                ],
              ),
            ),
            const SizedBox(width: 8),
            GameArt(
              kind: article.role.illustration == null
                  ? ArtKind.role
                  : ArtKind.illustration,
              name: plan.name,
              url: article.role.illustration ?? article.role.portrait,
              size: 94,
            ),
          ],
        ),
        Wrap(
          spacing: 8,
          crossAxisAlignment: WrapCrossAlignment.center,
          children: [
            if (_articles.length > 1)
              PressScale(
                child: TextButton.icon(
                  key: const ValueKey('guide-article-picker'),
                  onPressed: () => _chooseArticle(article),
                  icon: const Icon(Icons.swap_horiz_rounded, size: 18),
                  label: const Text('切换攻略'),
                ),
              ),
            PressScale(
              child: TextButton.icon(
                onPressed: () => _source(article),
                icon: const Icon(Icons.open_in_new_rounded, size: 17),
                label: const Text('查看原文'),
              ),
            ),
          ],
        ),
        if (plan.mode != null)
          Wrap(
            spacing: 8,
            children: [
              for (var i = 0; i < _plans.length; i++)
                PressScale(
                  child: ChoiceChip(
                    label: Text(_plans[i].mode!),
                    selected: i == _mode,
                    onSelected: (_) => setState(() => _mode = i),
                    showCheckmark: false,
                  ),
                ),
            ],
          ),
        const SizedBox(height: 12),
        AnimatedSwitcher(
          duration: motionDuration(context, 180),
          child: _PlanView(key: ObjectKey(plan), app: widget.app, plan: plan),
        ),
      ],
    );
  }
}

class _PlanView extends StatefulWidget {
  const _PlanView({super.key, required this.app, required this.plan});
  final AppState app;
  final GuidePlan plan;

  @override
  State<_PlanView> createState() => _PlanViewState();
}

class _PlanViewState extends State<_PlanView> {
  Future<String>? _advice;

  @override
  Widget build(BuildContext context) {
    final app = widget.app;
    final plan = widget.plan;
    final fit = app.compareGuide(plan);
    final team = fit.team;
    final displayed = team ?? plan.suggested;
    final notes = displayed == null ? <String>[] : plan.reasons(displayed);
  final hasRole = fit.available.contains(plan.name);
  final current = hasRole
        ? app.roles
              .where(
                (r) =>
                    (r['name'] == plan.name ||
                        (r['name'] == '漂泊者' &&
                            '漂泊者·${r['element']}' == plan.name)) &&
                    (fit.weapon == null ||
                        r['weapon']?['weapon']?['weaponName'] == fit.weapon ||
                        r['weapon']?['weaponName'] == fit.weapon),
              )
              .firstOrNull
        : null;
    final type = Theme.of(context).textTheme;
    final canAsk =
        app.settings.shareAccountData &&
        app.settings.model.isNotEmpty &&
        app.settings.baseUrl.isNotEmpty;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        SurfaceCard(
          color: const Color(0xFFEAF0FF),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(
                team == null ? '攻略推荐' : '当前档案可组',
                style: const TextStyle(
                  color: brandBlue,
                  fontWeight: FontWeight.w600,
                ),
              ),
              const SizedBox(height: 8),
              if (displayed != null)
                Row(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    for (final name in [plan.name, ...displayed])
                      Expanded(
                        child: NamedArt(
                          kind: ArtKind.role,
                          name: name,
                          url: plan.portraits[name],
                          size: 62,
                        ),
                      ),
                  ],
                )
              else
                const Text('该攻略没有提供完整配队'),
              if (hasRole && team == null && displayed != null)
                const Text('同步记录尚不足以确认完整队伍'),
              if (notes.isNotEmpty) ...[
                const SizedBox(height: 10),
                Text(
                  '${notes.join('。')}。',
                  style: const TextStyle(color: ink, height: 1.55),
                ),
              ],
              const SizedBox(height: 8),
              for (final slot in plan.slots)
                Padding(
                  padding: const EdgeInsets.only(top: 6),
                  child: Wrap(
                    spacing: 8,
                    runSpacing: 6,
                    crossAxisAlignment: WrapCrossAlignment.center,
                    children: [
                      for (final (index, name) in slot.indexed)
                        Row(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            if (index <= 1)
                              Padding(
                                padding: const EdgeInsets.only(right: 5),
                                child: Text(
                                  index == 0 ? '首选' : '替补',
                                  style: type.bodySmall,
                                ),
                              ),
                            GameArt(
                              kind: ArtKind.role,
                              name: name,
                              url: plan.portraits[name],
                              size: 26,
                            ),
                            const SizedBox(width: 4),
                            Flexible(
                              child: Text(
                                name,
                                style: const TextStyle(
                                  fontSize: 13,
                                  color: ink,
                                ),
                              ),
                            ),
                          ],
                        ),
                    ],
                  ),
                ),
              if (plan.combo != null) ...[
                const SizedBox(height: 14),
                Text(
                  plan.combo!,
                  style: const TextStyle(fontSize: 14, height: 1.6),
                ),
              ],
            ],
          ),
        ),
        const SizedBox(height: 16),
        if (hasRole && canAsk)
          FutureBuilder<String>(
            future: _advice,
            builder: (context, result) {
              final busy = result.connectionState == ConnectionState.waiting;
              return Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  ActionButton(
                    label: busy ? '正在分析搭配' : 'AI 搭配建议',
                    icon: Icons.auto_awesome_outlined,
                    onPressed: busy
                        ? null
                        : () => setState(() {
                            _advice = app.analyzeGuide(plan);
                          }),
                  ),
                  const SizedBox(height: 8),
                  Text('点按后仅向模型发送攻略目标、匹配队伍与该角色的技能和面板。', style: type.bodySmall),
                  if (!busy && result.hasError)
                    Text(
                      result.error is GuideTeamMismatch
                          ? '本次回答提到了队伍外的候选，已隐藏。请以档案匹配结果为准。'
                          : '未能完成分析，请检查模型配置或稍后重试。',
                      style: const TextStyle(color: Color(0xFF932E2E)),
                    ),
                  if (!busy && result.hasData)
                    MotionEntry(child: SurfaceCard(child: Text(result.data!))),
                ],
              );
            },
          )
        else
          Text(
            hasRole
                ? '在「连接」中配置模型并开启养成数据分享，可追加 AI 搭配建议。'
                : '仅展示公开攻略。选中含此角色的鸣潮档案后，可按已有队友搭配。',
            style: type.bodySmall,
          ),
        const SizedBox(height: 12),
        const SectionHeading(title: '养成对照', caption: '参考值来自攻略作者，实际数值来自上次同步'),
        SurfaceCard(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              if (fit.skillGaps.isNotEmpty) ...[
                Text(
                  '可提升技能　${fit.skillGaps.join('，')}',
                  style: const TextStyle(
                    color: brandBlue,
                    fontWeight: FontWeight.w600,
                  ),
                ),
                const SizedBox(height: 14),
              ],
              if (plan.stats.isNotEmpty || plan.skills.isNotEmpty) ...[
                _row('项目', '当前', '参考', header: true),
                for (final e in plan.stats.entries)
                  _row(e.key, fit.stats[e.key], e.value),
                if (plan.skills.isNotEmpty) const Divider(height: 22),
                for (final e in plan.skills.entries)
                  _row(
                    e.key,
                    fit.skills[e.key]?.toString(),
                    e.value.toString(),
                    art: plan.skillArt[e.key],
                  ),
                Text('— 表示尚无同步数据', style: type.bodySmall),
              ] else
                const Text('该攻略未提供面板或技能目标'),
              if (plan.otherSkills.isNotEmpty) ...[
                const Divider(height: 26),
                Text('其他技能', style: type.titleMedium),
                const SizedBox(height: 12),
                ArtGrid(
                  items: [
                    for (final skill in plan.otherSkills)
                      NamedArt(
                        kind: ArtKind.skill,
                        name: skill.name,
                        skillType: skill.type,
                        url: skill.icon,
                        size: 54,
                      ),
                  ],
                ),
              ],
            ],
          ),
        ),
        const SizedBox(height: 12),
        const SectionHeading(title: '武器与声骸'),
        SurfaceCard(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              if (fit.weapon case final String weapon) ...[
                _itemRow(
                  ArtKind.weapon,
                  weapon,
                  profileImage(
                    current?['weapon']?['weapon']?['weaponIcon'] ??
                        current?['weapon']?['weaponIcon'] ??
                        current?['weapon']?['iconUrl'],
                    'weapon_icon',
                  ),
                  '当前武器',
                ),
                const Divider(height: 24),
              ],
              if (plan.weapons.isNotEmpty) ...[
                Text('推荐武器', style: type.titleMedium),
                const SizedBox(height: 12),
                ArtGrid(
                  items: [
                    for (final weapon in plan.weapons)
                      NamedArt(
                        kind: ArtKind.weapon,
                        name: weapon.name,
                        url: weapon.icon,
                      ),
                  ],
                ),
              ],
              for (final (i, echo) in plan.echoes.indexed) ...[
                const Divider(height: 28),
                if (echo.main case final GuideItem main)
                  _itemRow(
                    ArtKind.echo,
                    main.name,
                    main.icon,
                    i == 0 ? '主声骸 · 推荐方案' : '主声骸 · 备选方案',
                  ),
                if (echo.sets.isNotEmpty)
                  Padding(
                    padding: const EdgeInsets.only(top: 12),
                    child: Wrap(
                      spacing: 12,
                      runSpacing: 6,
                      children: [
                        for (final set in echo.sets)
                          Row(
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              GameArt(
                                kind: ArtKind.set,
                                name: set.name,
                                url: set.icon,
                                size: 24,
                              ),
                              const SizedBox(width: 5),
                              Flexible(
                                child: Text(
                                  set.name,
                                  style: const TextStyle(
                                    fontSize: 13,
                                    color: ink,
                                  ),
                                ),
                              ),
                            ],
                          ),
                      ],
                    ),
                  ),
                if (echo.stats.isNotEmpty) ...[
                  const SizedBox(height: 8),
                  Text(
                    echo.stats.join(' · '),
                    style: const TextStyle(height: 1.65),
                  ),
                ],
              ],
              if (plan.weapons.isEmpty && plan.echoes.isEmpty)
                const Text('该攻略未提供装备推荐'),
            ],
          ),
        ),
      ],
    );
  }

  Widget _itemRow(ArtKind kind, String name, String? url, String label) => Row(
    children: [
      GameArt(kind: kind, name: name, url: url, size: 62),
      const SizedBox(width: 12),
      Expanded(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(label, style: Theme.of(context).textTheme.bodySmall),
            const SizedBox(height: 4),
            Text(name, style: Theme.of(context).textTheme.titleMedium),
          ],
        ),
      ),
    ],
  );

  Widget _row(
    String name,
    String? actual,
    String goal, {
    bool header = false,
    GuideItem? art,
  }) => Padding(
    padding: const EdgeInsets.only(bottom: 10),
    child: DefaultTextStyle.merge(
      style: TextStyle(
        fontSize: 14,
        fontWeight: header ? FontWeight.w700 : FontWeight.w500,
      ),
      child: Row(
        children: [
          Expanded(
            flex: 6,
            child: art == null
                ? Text(name)
                : Row(
                    children: [
                      GameArt(
                        kind: ArtKind.skill,
                        name: art.name,
                        url: art.icon,
                        size: 46,
                      ),
                      const SizedBox(width: 8),
                      Expanded(
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            SkillTypeLabel(name),
                            const SizedBox(height: 4),
                            Text(
                              art.name,
                              style: const TextStyle(
                                fontSize: 14,
                                color: ink,
                                fontWeight: FontWeight.w700,
                              ),
                            ),
                          ],
                        ),
                      ),
                    ],
                  ),
          ),
          Expanded(
            flex: 3,
            child: Text(
              actual ?? '—',
              textAlign: TextAlign.end,
              style: const TextStyle(color: ink),
            ),
          ),
          Expanded(
            flex: 3,
            child: Text(
              goal,
              textAlign: TextAlign.end,
              style: const TextStyle(color: brandBlue),
            ),
          ),
        ],
      ),
    ),
  );
}
