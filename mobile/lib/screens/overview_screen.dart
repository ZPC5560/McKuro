// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import '../app_state.dart';
import '../services/snapshot_summary.dart';
import '../widgets/account_selector.dart';
import '../widgets/companion_widgets.dart';

class OverviewScreen extends StatelessWidget {
  const OverviewScreen({
    super.key,
    required this.state,
    required this.navigate,
  });
  final AppState state;
  final ValueChanged<int> navigate;

  @override
  Widget build(BuildContext context) {
    final account = state.effectiveAccount;
    return RefreshIndicator(
      onRefresh: state.isPaired ? state.sync : () async {},
      child: ListView(
        padding: const EdgeInsets.fromLTRB(20, 16, 20, 28),
        physics: const AlwaysScrollableScrollPhysics(),
        children: [
          Text(
            '你的养成进度\n随时掌握',
            style: Theme.of(context).textTheme.headlineLarge,
          ),
          const SizedBox(height: 10),
          const Text('从桌面接续，把资源留给值得的下一步'),
          const SizedBox(height: 24),
          SurfaceCard(
            color: const Color(0xFFEAF0FF),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  children: [
                    const Icon(Icons.sync_rounded, color: brandBlue, size: 22),
                    const SizedBox(width: 9),
                    Expanded(
                      child: Text(
                        state.desktopName ?? '连接你的 McKuro',
                        style: const TextStyle(
                          color: brandBlue,
                          fontSize: 15,
                          fontWeight: FontWeight.w700,
                        ),
                      ),
                    ),
                    if (state.snapshot != null)
                      const StatusPill(label: '本地快照', active: true),
                  ],
                ),
                const SizedBox(height: 12),
                Text(
                  state.syncedAt == null
                      ? '同一 Wi-Fi，输入配对码即可同步角色和游戏数据'
                      : '上次同步 ${displayTime(state.syncedAt)}',
                  style: const TextStyle(
                    fontSize: 13,
                    color: Color(0xFF516A9C),
                  ),
                ),
                const SizedBox(height: 18),
                ActionButton(
                  label: state.isPaired ? '同步桌面数据' : '开始配对',
                  icon: state.isPaired
                      ? Icons.refresh_rounded
                      : Icons.add_link_rounded,
                  onPressed: state.busy || state.chatting
                      ? null
                      : state.isPaired
                      ? state.sync
                      : () => navigate(3),
                ),
              ],
            ),
          ),
          const SizedBox(height: 24),
          if (state.snapshot == null) ...[
            EmptyPanel(
              icon: Icons.grid_view_rounded,
              title: '养成档案，等你接续',
              description: '配对后，在这里查看角色、每日资源和挑战记录。\n手机端无需登录库街区。',
            ),
            const SizedBox(height: 18),
          ] else ...[
            AccountSelector(state: state),
            const SizedBox(height: 22),
            if (state.needsAccount)
              const EmptyPanel(
                icon: Icons.switch_account_outlined,
                title: '选择要查看的账号',
                description: '点按上方账号卡片，选择要查看的角色。',
              )
            else if (account == null)
              const EmptyPanel(
                icon: Icons.person_outline_rounded,
                title: '还没有账号快照',
                description: '先在桌面端查看对应游戏的数据，再点击同步。',
              )
            else ...[
              SectionHeading(
                title: '养成档案',
                caption: account['name'] is String && account['name'] != '本地记录（未关联账号）'
                    ? '${account['name']} · 各项数据保留原始采集时间'
                    : '各项数据保留原始采集时间',
                action: PressScale(
                  child: TextButton(
                    onPressed: () => navigate(1),
                    child: const Text('查看角色'),
                  ),
                ),
              ),
              SurfaceCard(
                onTap: () => navigate(1),
                child: Row(
                  children: [
                    Container(
                      width: 50,
                      height: 50,
                      decoration: BoxDecoration(
                        color: const Color(0xFFEDF2FF),
                        borderRadius: BorderRadius.circular(17),
                      ),
                      child: const Icon(
                        Icons.people_alt_outlined,
                        color: brandBlue,
                      ),
                    ),
                    const SizedBox(width: 16),
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          const Text(
                            '我的角色',
                            style: TextStyle(
                              fontSize: 15,
                              fontWeight: FontWeight.w600,
                              color: ink,
                            ),
                          ),
                          const SizedBox(height: 4),
                          Text(
                            _roleCaption(account),
                            style: const TextStyle(
                              fontSize: 12,
                              color: mutedInk,
                            ),
                          ),
                        ],
                      ),
                    ),
                    const Icon(
                      Icons.arrow_forward_rounded,
                      color: brandBlue,
                      size: 21,
                    ),
                  ],
                ),
              ),
              const SizedBox(height: 12),
              LayoutBuilder(
                builder: (context, constraints) => Wrap(
                  spacing: 12,
                  runSpacing: 12,
                  children: [
                    for (final item in const [
                      ('daily', '今日数据', Icons.bolt_rounded),
                      ('challenges', '挑战进度', Icons.flag_outlined),
                      ('gacha', '抽卡记录', Icons.style_outlined),
                      ('playTime', '游玩时长', Icons.schedule_rounded),
                    ])
                      SizedBox(
                        width: (constraints.maxWidth - 12) / 2,
                        child: _SectionTile(
                          title: item.$2,
                          icon: item.$3,
                          section: account[item.$1] as Map<String, dynamic>?,
                        ),
                      ),
                  ],
                ),
              ),
              const SizedBox(height: 24),
            ],
          ],
          SurfaceCard(
            onTap: () => navigate(2),
            child: Row(
              children: [
                const Icon(
                  Icons.auto_awesome_outlined,
                  color: brandBlue,
                  size: 26,
                ),
                const SizedBox(width: 15),
                const Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        '让下一步更清晰',
                        style: TextStyle(
                          fontSize: 16,
                          fontWeight: FontWeight.w700,
                          color: ink,
                        ),
                      ),
                      SizedBox(height: 5),
                      Text(
                        '结合角色养成与挑战记录，制定提升计划',
                        style: TextStyle(fontSize: 12, color: mutedInk),
                      ),
                    ],
                  ),
                ),
                const Icon(Icons.chevron_right_rounded, color: mutedInk),
              ],
            ),
          ),
        ],
      ),
    );
  }

  String _roleCaption(Map<String, dynamic> account) {
    final section = account['roles'];
    if (section is Map && section['status'] == 'available') {
      return '${state.roles.length} 位角色 · 点击查看一图流档案';
    }
    return '尚未取得角色数据';
  }
}

class _SectionTile extends StatelessWidget {
  const _SectionTile({
    required this.title,
    required this.icon,
    required this.section,
  });
  final String title;
  final IconData icon;
  final Map<String, dynamic>? section;

  @override
  Widget build(BuildContext context) {
    final available = section?['status'] == 'available';
    final preview = _preview();
    return SurfaceCard(
      padding: const EdgeInsets.all(15),
      onTap: () => _openDetails(context),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Container(
                width: 34,
                height: 34,
                decoration: BoxDecoration(
                  color: available ? const Color(0xFFEDF2FF) : const Color(0xFFF1F3F6),
                  borderRadius: BorderRadius.circular(12),
                ),
                child: Icon(icon, color: available ? brandBlue : mutedInk, size: 19),
              ),
              const Spacer(),
              Icon(
                Icons.chevron_right_rounded,
                color: available ? const Color(0xFF8896AA) : const Color(0xFFB3BDCB),
                size: 19,
              ),
            ],
          ),
          const SizedBox(height: 12),
          Text(
            title,
            style: const TextStyle(
              fontSize: 14,
              fontWeight: FontWeight.w600,
              color: ink,
            ),
          ),
          const SizedBox(height: 4),
          Text(
            preview,
            maxLines: 2,
            overflow: TextOverflow.ellipsis,
            style: TextStyle(
              fontSize: available ? 12.5 : 11.5,
              height: 1.35,
              fontWeight: available ? FontWeight.w700 : FontWeight.w500,
              color: available ? ink : mutedInk,
            ),
          ),
          const SizedBox(height: 8),
          Text(
            available
                ? '已同步 · ${displayTime(section?['capturedAt'])}'
                : '暂无数据 · 点按查看说明',
            style: const TextStyle(fontSize: 10.5, color: mutedInk),
          ),
        ],
      ),
    );
  }

  String _preview() {
    final available = section?['status'] == 'available';
    if (!available) return '桌面端尚未缓存';
    final data = section?['data'];
    if (title == '今日数据') {
      final daily = readDaily(data);
      if (daily.metrics.isEmpty) return '暂无指标';
      final energy = daily.find('energy') ?? daily.metrics.first;
      final current = energy.current;
      final total = energy.total;
      return [
        energy.name,
        if (current != null && total != null && total > 0) '$current/$total' else if (current != null) '$current',
      ].join(' ');
    }
    if (title == '挑战进度') {
      final summary = readChallenges(section);
      if (summary.modes.isEmpty) return '暂无挑战记录';
      return summary.modes.first.headline;
    }
    if (title == '抽卡记录') {
      final gacha = readGacha(data);
      if (gacha == null) return '暂无抽卡记录';
      return '${gacha.totalPulls} 抽 · 五星 ${gacha.goldCount}';
    }
    final play = readPlayTime(data);
    if (play == null) return '暂无时长记录';
    return play.durationText;
  }

  void _openDetails(BuildContext context) {
    showModalBottomSheet<void>(
      context: context,
      isScrollControlled: true,
      useSafeArea: true,
      backgroundColor: pageBackground,
      showDragHandle: true,
      sheetAnimationStyle: AnimationStyle(
        duration: motionDuration(context),
        reverseDuration: motionDuration(context, 180),
      ),
      builder: (context) => _SectionDetailSheet(title: title, icon: icon, section: section),
    );
  }
}

class _SectionDetailSheet extends StatelessWidget {
  const _SectionDetailSheet({
    required this.title,
    required this.icon,
    required this.section,
  });
  final String title;
  final IconData icon;
  final Map<String, dynamic>? section;

  @override
  Widget build(BuildContext context) {
    final available = section?['status'] == 'available';
    final data = section?['data'];
    return ConstrainedBox(
      constraints: BoxConstraints(
        maxHeight: MediaQuery.sizeOf(context).height * .86,
      ),
      child: ListView(
        shrinkWrap: true,
        padding: const EdgeInsets.fromLTRB(20, 2, 20, 28),
        children: [
          Row(
            children: [
              Container(
                width: 40,
                height: 40,
                decoration: BoxDecoration(
                  color: const Color(0xFFE8F0FF),
                  borderRadius: BorderRadius.circular(14),
                ),
                child: Icon(icon, color: brandBlue, size: 22),
              ),
              const SizedBox(width: 12),
              Expanded(
                child: Text(title, style: Theme.of(context).textTheme.headlineMedium),
              ),
            ],
          ),
          const SizedBox(height: 8),
          Text(
            available
                ? '桌面缓存 · 采集于 ${displayTime(section?['capturedAt'])}'
                : '桌面端尚未缓存这项数据',
            style: Theme.of(context).textTheme.bodySmall,
          ),
          if (available && section?['reason'] is String) ...[
            const SizedBox(height: 4),
            Text(
              section!['reason'] as String,
              style: Theme.of(context).textTheme.bodySmall,
            ),
          ],
          const SizedBox(height: 18),
          if (!available)
            SurfaceCard(
              child: Text(
                section?['reason'] is String
                    ? section!['reason'] as String
                    : '桌面端尚未缓存这项数据',
              ),
            )
          else
            switch (title) {
              '今日数据' => _DailyDetails(summary: readDaily(data)),
              '抽卡记录' => _GachaDetails(summary: readGacha(data)),
              '挑战进度' => _ChallengeDetails(summary: readChallenges(section)),
              '游玩时长' => _PlayTimeDetails(summary: readPlayTime(data)),
              _ => SurfaceCard(child: DataFields(value: data)),
            },
        ],
      ),
    );
  }
}

class _DailyDetails extends StatelessWidget {
  const _DailyDetails({required this.summary});
  final DailySummary summary;

  @override
  Widget build(BuildContext context) {
    if (summary.metrics.isEmpty) {
      return const SurfaceCard(child: Text('尚无每日资源明细，请先在桌面端刷新今日数据。'));
    }
    return Column(
      children: [
        for (final metric in summary.metrics)
          Padding(
            padding: const EdgeInsets.only(bottom: 10),
            child: _MetricCard(
              metric: metric,
              accent: _metricColor(metric.id),
              icon: _metricIcon(metric.id),
            ),
          ),
      ],
    );
  }

  Color _metricColor(String id) => switch (id) {
    'energy' || 'serum' => const Color(0xFF2E6BD6),
    'storeEnergy' => const Color(0xFF3F7DC4),
    'liveness' || 'activity' => const Color(0xFF2F8E68),
    'weekly' || 'dorm' => const Color(0xFF8A63D2),
    _ => brandBlue,
  };

  IconData _metricIcon(String id) => switch (id) {
    'energy' || 'serum' => Icons.water_drop_rounded,
    'storeEnergy' || 'dorm' => Icons.inventory_2_outlined,
    'liveness' || 'activity' => Icons.local_fire_department_rounded,
    'weekly' => Icons.event_available_rounded,
    _ => Icons.bolt_rounded,
  };
}

class _MetricCard extends StatelessWidget {
  const _MetricCard({
    required this.metric,
    required this.accent,
    required this.icon,
  });
  final DailyMetric metric;
  final Color accent;
  final IconData icon;

  @override
  Widget build(BuildContext context) {
    final current = metric.current;
    final total = metric.total;
    final fraction = progressFraction(current, total);
    final over = current != null && total != null && total > 0 && current > total;
    final display = current == null
        ? '未提供'
        : total != null && total > 0
        ? '$current / $total'
        : '$current';
    return SurfaceCard(
      padding: const EdgeInsets.fromLTRB(16, 15, 16, 15),
      child: Row(
        children: [
          Container(
            width: 42,
            height: 42,
            decoration: BoxDecoration(
              color: accent.withValues(alpha: .10),
              borderRadius: BorderRadius.circular(14),
            ),
            child: Icon(icon, color: accent, size: 22),
          ),
          const SizedBox(width: 13),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  children: [
                    Expanded(
                      child: Text(
                        metric.name,
                        style: const TextStyle(fontSize: 14, fontWeight: FontWeight.w700, color: ink),
                      ),
                    ),
                    Text(
                      display,
                      style: TextStyle(fontSize: 17, fontWeight: FontWeight.w800, color: accent),
                    ),
                  ],
                ),
                if (fraction != null) ...[
                  const SizedBox(height: 9),
                  ClipRRect(
                    borderRadius: BorderRadius.circular(4),
                    child: LinearProgressIndicator(
                      value: fraction,
                      minHeight: 5,
                      backgroundColor: accent.withValues(alpha: .12),
                      valueColor: AlwaysStoppedAnimation(accent),
                    ),
                  ),
                  if (over) ...[
                    const SizedBox(height: 5),
                    const Text('已超出自然恢复上限', style: TextStyle(fontSize: 10.5, color: mutedInk)),
                  ],
                ],
              ],
            ),
          ),
        ],
      ),
    );
  }
}

class _GachaDetails extends StatelessWidget {
  const _GachaDetails({required this.summary});
  final GachaSummary? summary;

  @override
  Widget build(BuildContext context) {
    final gacha = summary;
    if (gacha == null) return const SurfaceCard(child: Text('尚无抽卡记录。'));
    final pools = gacha.pools;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        SurfaceCard(
          color: const Color(0xFFEAF0FF),
          child: Row(
            children: [
              Expanded(
                child: _BigMetric(label: '累计唤取', value: '${gacha.totalPulls}', suffix: '抽', color: brandBlue),
              ),
              Container(width: 1, height: 44, color: brandBlue.withValues(alpha: .16)),
              Expanded(
                child: _BigMetric(label: '五星', value: '${gacha.goldCount}', suffix: '件', color: const Color(0xFFB07A12)),
              ),
              Container(width: 1, height: 44, color: brandBlue.withValues(alpha: .16)),
              Expanded(
                child: _BigMetric(label: '四星', value: '${gacha.records.where((r) => r.quality == 4).fold<int>(0, (s, r) => s + r.count)}', suffix: '件', color: const Color(0xFF6F5AC8)),
              ),
            ],
          ),
        ),
        if (pools.isNotEmpty) ...[
          const SizedBox(height: 16),
          const SectionHeading(title: '各卡池统计'),
          SurfaceCard(
            padding: const EdgeInsets.fromLTRB(16, 8, 16, 10),
            child: Column(
              children: [
                for (final (index, pool) in pools.indexed) ...[
                  if (index > 0) const Divider(height: 18),
                  Padding(
                    padding: const EdgeInsets.symmetric(vertical: 6),
                    child: Row(
                      children: [
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Text(pool.name, style: const TextStyle(fontSize: 14, fontWeight: FontWeight.w700, color: ink)),
                              if (pool.lastTime != null && pool.lastTime!.isNotEmpty) ...[
                                const SizedBox(height: 2),
                                Text('最近 ${displayTime(pool.lastTime)}', style: const TextStyle(fontSize: 11, color: mutedInk)),
                              ],
                            ],
                          ),
                        ),
                        Column(
                          crossAxisAlignment: CrossAxisAlignment.end,
                          children: [
                            Text('${pool.pulls} 抽', style: const TextStyle(fontSize: 14, fontWeight: FontWeight.w800, color: ink)),
                            const SizedBox(height: 2),
                            Text(
                              '五星 ${pool.fiveStars} · 四星 ${pool.fourStars}',
                              style: TextStyle(
                                fontSize: 11,
                                fontWeight: FontWeight.w600,
                                color: pool.fiveStars > 0 ? const Color(0xFFB07A12) : mutedInk,
                              ),
                            ),
                            if (pool.currentPity != null) ...[
                              const SizedBox(height: 2),
                              Text(
                                '已垫 ${pool.currentPity} 抽',
                                style: const TextStyle(fontSize: 11, fontWeight: FontWeight.w600, color: mutedInk),
                              ),
                            ],
                          ],
                        ),
                      ],
                    ),
                  ),
                ],
              ],
            ),
          ),
        ],
        const SizedBox(height: 16),
        SectionHeading(title: '五星记录', caption: '按最近时间排序 · 共 ${gacha.fiveStarRecords.length} 条 · 抽数含本次'),
        if (gacha.fiveStarRecords.isEmpty)
          const SurfaceCard(child: Text('这段记录中没有五星结果。'))
        else
          SurfaceCard(
            padding: const EdgeInsets.fromLTRB(16, 8, 16, 10),
            child: Column(
              children: [
                if (gacha.fiveStarRecords.every((r) => r.pulls == null)) ...[
                  const Padding(
                    padding: EdgeInsets.only(top: 6, bottom: 4),
                    child: Text('同步最新桌面数据后，可显示每个五星的出货抽数与 UP/歪标注。', style: TextStyle(fontSize: 12, color: mutedInk)),
                  ),
                  const Divider(height: 14),
                ],
                for (final (index, record) in gacha.fiveStarRecords.take(50).indexed) ...[
                  if (index > 0) const Divider(height: 18),
                  Padding(
                    padding: const EdgeInsets.symmetric(vertical: 6),
                    child: Row(
                      children: [
                        Container(
                          width: 28,
                          height: 28,
                          decoration: BoxDecoration(
                            color: const Color(0xFFFEF5DF),
                            borderRadius: BorderRadius.circular(10),
                          ),
                          child: const Icon(Icons.star_rounded, size: 18, color: Color(0xFFD69A1F)),
                        ),
                        const SizedBox(width: 10),
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Row(
                                children: [
                                  Flexible(
                                    child: Text(record.name, overflow: TextOverflow.ellipsis, style: const TextStyle(fontSize: 14, fontWeight: FontWeight.w700, color: ink)),
                                  ),
                                  if (record.offBanner != null) ...[
                                    const SizedBox(width: 6),
                                    _UpFlagBadge(offBanner: record.offBanner!),
                                  ],
                                ],
                              ),
                              const SizedBox(height: 2),
                              Text(
                                '${poolName(record.poolType)}${record.time.isNotEmpty ? ' · ${displayTime(record.time)}' : ''}',
                                style: const TextStyle(fontSize: 11, color: mutedInk),
                              ),
                            ],
                          ),
                        ),
                        if (record.pulls != null) ...[
                          const SizedBox(width: 8),
                          Text(
                            '${record.pulls} 抽',
                            style: TextStyle(
                              fontSize: 15,
                              fontWeight: FontWeight.w800,
                              color: record.pulls! <= 40
                                  ? const Color(0xFF2A7A4B)
                                  : record.pulls! >= 70
                                      ? const Color(0xFFC34A36)
                                      : brandBlue,
                            ),
                          ),
                        ],
                        if (record.count > 1)
                          Padding(
                            padding: const EdgeInsets.only(left: 4),
                            child: Text('× ${record.count}', style: const TextStyle(fontSize: 12, fontWeight: FontWeight.w700, color: mutedInk)),
                          ),
                      ],
                    ),
                  ),
                ],
              ],
            ),
          ),
        if (gacha.records.isNotEmpty) ...[
          const SizedBox(height: 16),
          SectionHeading(title: '最近记录', caption: '仅显示最近 10 条'),
          SurfaceCard(
            padding: const EdgeInsets.fromLTRB(16, 8, 16, 10),
            child: Column(
              children: [
                for (final (index, record) in gacha.records.take(10).indexed) ...[
                  if (index > 0) const Divider(height: 16),
                  Padding(
                    padding: const EdgeInsets.symmetric(vertical: 5),
                    child: Row(
                      children: [
                        _QualityDot(quality: record.quality),
                        const SizedBox(width: 8),
                        Expanded(
                          child: Text(
                            record.name,
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style: TextStyle(
                              fontSize: 13,
                              fontWeight: record.quality == 5 ? FontWeight.w700 : FontWeight.w500,
                              color: ink,
                            ),
                          ),
                        ),
                        const SizedBox(width: 8),
                        Text(
                          record.time.isNotEmpty && record.time.length >= 16
                              ? record.time.substring(5, 16)
                              : record.time,
                          style: const TextStyle(fontSize: 11, color: mutedInk),
                        ),
                        if (record.offBanner != null) ...[
                          const SizedBox(width: 6),
                          _UpFlagBadge(offBanner: record.offBanner!),
                        ],
                      ],
                    ),
                  ),
                ],
              ],
            ),
          ),
        ],
      ],
    );
  }
}

class _UpFlagBadge extends StatelessWidget {
  const _UpFlagBadge({required this.offBanner});
  final bool offBanner;

  @override
  Widget build(BuildContext context) {
    final bg = offBanner ? const Color(0xFFFFEBE9) : const Color(0xFFE6F6EC);
    final fg = offBanner ? const Color(0xFFC24136) : const Color(0xFF23804A);
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 7, vertical: 2),
      decoration: BoxDecoration(color: bg, borderRadius: BorderRadius.circular(8)),
      child: Text(
        offBanner ? '歪' : 'UP',
        style: TextStyle(fontSize: 11, fontWeight: FontWeight.w800, color: fg),
      ),
    );
  }
}

class _QualityDot extends StatelessWidget {
  const _QualityDot({required this.quality});
  final int quality;

  @override
  Widget build(BuildContext context) {
    final color = switch (quality) {
      5 => const Color(0xFFD69A1F),
      4 => const Color(0xFF8B6EE0),
      3 => const Color(0xFF6CA5DD),
      _ => const Color(0xFF9AA6B8),
    };
    return Container(
      width: 8,
      height: 8,
      decoration: BoxDecoration(color: color, shape: BoxShape.circle),
    );
  }
}

class _BigMetric extends StatelessWidget {
  const _BigMetric({
    required this.label,
    required this.value,
    required this.suffix,
    required this.color,
  });
  final String label;
  final String value;
  final String suffix;
  final Color color;

  @override
  Widget build(BuildContext context) => Column(
    children: [
      Text.rich(
        TextSpan(
          children: [
            TextSpan(
              text: value,
              style: TextStyle(fontSize: 22, fontWeight: FontWeight.w800, color: color),
            ),
            TextSpan(
              text: ' $suffix',
              style: TextStyle(fontSize: 11, fontWeight: FontWeight.w600, color: color.withValues(alpha: .8)),
            ),
          ],
        ),
      ),
      const SizedBox(height: 3),
      Text(label, style: const TextStyle(fontSize: 11.5, color: mutedInk)),
    ],
  );
}

class _ChallengeDetails extends StatelessWidget {
  const _ChallengeDetails({required this.summary});
  final ChallengeSummary summary;

  @override
  Widget build(BuildContext context) {
    if (summary.modes.isEmpty) {
      return SurfaceCard(
        child: Text(
          summary.reason ?? '尚无挑战记录，请先在桌面端打开对应挑战页面再同步。',
        ),
      );
    }
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        if (summary.reason != null && summary.reason!.isNotEmpty) ...[
          Text(
            summary.reason!,
            style: Theme.of(context).textTheme.bodySmall,
          ),
          const SizedBox(height: 10),
        ],
        for (final mode in summary.modes)
          Padding(
            padding: const EdgeInsets.only(bottom: 12),
            child: _ChallengeModeCard(mode: mode),
          ),
      ],
    );
  }
}

class _ChallengeModeCard extends StatelessWidget {
  const _ChallengeModeCard({required this.mode});
  final ChallengeModeSummary mode;

  @override
  Widget build(BuildContext context) {
    return SurfaceCard(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Container(
                width: 34,
                height: 34,
                decoration: BoxDecoration(
                  color: const Color(0xFFEDF2FF),
                  borderRadius: BorderRadius.circular(12),
                ),
                child: const Icon(Icons.emoji_events_outlined, size: 19, color: brandBlue),
              ),
              const SizedBox(width: 10),
              Expanded(
                child: Text(
                  mode.label,
                  style: const TextStyle(fontSize: 14, fontWeight: FontWeight.w700, color: ink),
                ),
              ),
              Text(
                mode.headline,
                style: const TextStyle(fontSize: 17, fontWeight: FontWeight.w800, color: brandBlue),
              ),
            ],
          ),
          if (mode.detail.isNotEmpty) ...[
            const SizedBox(height: 10),
            Text(mode.detail, style: const TextStyle(fontSize: 12.5, height: 1.5, color: mutedInk)),
          ],
          if (mode.progress != null) ...[
            const SizedBox(height: 10),
            ClipRRect(
              borderRadius: BorderRadius.circular(4),
              child: LinearProgressIndicator(
                value: mode.progress!.clamp(0.0, 1.0),
                minHeight: 5,
                backgroundColor: const Color(0xFFE5EDFF),
                valueColor: const AlwaysStoppedAnimation(brandBlue),
              ),
            ),
          ],
          if (mode.teams.isNotEmpty) ...[
            const SizedBox(height: 10),
            Wrap(
              spacing: 6,
              runSpacing: 6,
              children: [
                for (final (index, score) in mode.teams.indexed)
                  Container(
                    padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
                    decoration: BoxDecoration(
                      color: const Color(0xFFF3F6FC),
                      borderRadius: BorderRadius.circular(8),
                    ),
                    child: Text(
                      '队伍 ${index + 1} · $score',
                      style: const TextStyle(fontSize: 11, fontWeight: FontWeight.w600, color: ink),
                    ),
                  ),
              ],
            ),
          ],
        ],
      ),
    );
  }
}

class _PlayTimeDetails extends StatelessWidget {
  const _PlayTimeDetails({required this.summary});
  final PlayTimeSummary? summary;

  @override
  Widget build(BuildContext context) {
    final play = summary;
    if (play == null) return const SurfaceCard(child: Text('尚无游玩时长记录。'));
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        SurfaceCard(
          color: const Color(0xFFEAF0FF),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              const Text('累计游玩', style: TextStyle(fontSize: 12, color: Color(0xFF516A9C), fontWeight: FontWeight.w600)),
              const SizedBox(height: 6),
              Text(
                play.durationText,
                style: const TextStyle(fontSize: 27, fontWeight: FontWeight.w800, color: brandBlue),
              ),
              const SizedBox(height: 10),
              Text(
                '共 ${play.sessionCount} 次已记录会话 · ${compactNumber(play.totalSeconds)} 秒',
                style: const TextStyle(fontSize: 12, color: Color(0xFF516A9C)),
              ),
            ],
          ),
        ),
        const SizedBox(height: 12),
        SurfaceCard(
          padding: const EdgeInsets.fromLTRB(16, 10, 16, 10),
          child: Column(
            children: [
              _TimeRow(label: '首次游玩', value: displayTime(play.firstSessionAt), icon: Icons.play_circle_outline_rounded),
              const Divider(height: 18),
              _TimeRow(label: '最近游玩', value: displayTime(play.lastSessionAt), icon: Icons.history_rounded),
            ],
          ),
        ),
        const SizedBox(height: 10),
        const Text(
          '仅统计本启动器已记录的会话，不代表游戏内全部历史时长。',
          style: TextStyle(fontSize: 11.5, height: 1.5, color: mutedInk),
        ),
      ],
    );
  }
}

class _TimeRow extends StatelessWidget {
  const _TimeRow({required this.label, required this.value, required this.icon});
  final String label;
  final String value;
  final IconData icon;

  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.symmetric(vertical: 5),
    child: Row(
      children: [
        Icon(icon, size: 18, color: brandBlue),
        const SizedBox(width: 9),
        Expanded(child: Text(label, style: const TextStyle(fontSize: 13, color: mutedInk))),
        Text(value, style: const TextStyle(fontSize: 13, fontWeight: FontWeight.w700, color: ink)),
      ],
    ),
  );
}
