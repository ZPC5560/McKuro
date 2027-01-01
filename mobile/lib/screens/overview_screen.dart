// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import '../app_state.dart';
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
    final account = state.selectedAccount;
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
                description: '请核对上方的区服和 UID，再查看养成数据。',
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
                caption: '各项数据保留原始采集时间',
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
                      ('daily', '每日资源', Icons.bolt_rounded),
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
                        '结合角色数据与最新攻略，制定养成计划',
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
      return '${state.roles.length} 位角色 · 点击查看养成详情';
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
    return SurfaceCard(
      padding: const EdgeInsets.all(17),
      onTap: () => showModalBottomSheet<void>(
        context: context,
        isScrollControlled: true,
        useSafeArea: true,
        backgroundColor: pageBackground,
        showDragHandle: true,
        sheetAnimationStyle: AnimationStyle(
          duration: motionDuration(context),
          reverseDuration: motionDuration(context, 180),
        ),
        builder: (context) => DraggableScrollableSheet(
          expand: false,
          initialChildSize: .7,
          minChildSize: .35,
          maxChildSize: .92,
          builder: (context, scrollController) => ListView(
            controller: scrollController,
            padding: const EdgeInsets.fromLTRB(22, 2, 22, 28),
            children: [
              Text(title, style: Theme.of(context).textTheme.headlineMedium),
              const SizedBox(height: 10),
              Text('桌面缓存 · ${displayTime(section?['capturedAt'])}'),
              const SizedBox(height: 22),
              SurfaceCard(
                child: available
                    ? DataFields(value: section?['data'])
                    : Text(
                        section?['reason'] is String
                            ? section!['reason'] as String
                            : '桌面端尚未缓存这项数据',
                      ),
              ),
            ],
          ),
        ),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Icon(icon, color: available ? brandBlue : mutedInk, size: 24),
          const SizedBox(height: 19),
          Text(
            title,
            style: const TextStyle(
              fontSize: 15,
              fontWeight: FontWeight.w600,
              color: ink,
            ),
          ),
          const SizedBox(height: 5),
          Text(
            available ? '已同步 · 查看明细' : '暂无数据',
            style: const TextStyle(fontSize: 11, color: mutedInk),
          ),
        ],
      ),
    );
  }
}
