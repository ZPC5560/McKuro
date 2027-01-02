// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import '../app_state.dart';
import 'companion_widgets.dart';

class AccountSelector extends StatelessWidget {
  const AccountSelector({super.key, required this.state});
  final AppState state;

  @override
  Widget build(BuildContext context) {
    if (state.games.isEmpty) return const SizedBox.shrink();
    final choices = state.accountChoices;
    final selected = state.selectedAccount;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        _GameSwitcher(state: state),
        if (choices.isNotEmpty) ...[
          const SizedBox(height: 14),
          _AccountPicker(state: state, choices: choices, selected: selected),
        ],
      ],
    );
  }
}

class _GameSwitcher extends StatelessWidget {
  const _GameSwitcher({required this.state});
  final AppState state;

  @override
  Widget build(BuildContext context) {
    final games = state.games;
    return Container(
      padding: const EdgeInsets.all(4),
      decoration: BoxDecoration(
        color: const Color(0xFFE9EEF8),
        borderRadius: BorderRadius.circular(18),
      ),
      child: Row(
        children: [
          for (final game in games)
            Expanded(
              child: _GamePill(
                label: game['name'] as String,
                selected: game['id'] == state.selectedGameId,
                enabled: !state.chatting && !state.busy,
                onTap: () => state.selectGame(game['id'] as String),
              ),
            ),
        ],
      ),
    );
  }
}

class _GamePill extends StatelessWidget {
  const _GamePill({
    required this.label,
    required this.selected,
    required this.enabled,
    required this.onTap,
  });
  final String label;
  final bool selected;
  final bool enabled;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final content = Material(
      color: selected ? Colors.white : Colors.transparent,
      borderRadius: BorderRadius.circular(14),
      clipBehavior: Clip.antiAlias,
      child: InkWell(
        onTap: enabled ? onTap : null,
        child: Padding(
          padding: const EdgeInsets.symmetric(vertical: 11, horizontal: 10),
          child: Row(
            mainAxisAlignment: MainAxisAlignment.center,
            children: [
              if (selected) ...[
                Container(
                  width: 6,
                  height: 6,
                  decoration: const BoxDecoration(
                    color: brandBlue,
                    shape: BoxShape.circle,
                  ),
                ),
                const SizedBox(width: 6),
              ],
              Flexible(
                child: Text(
                  label,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: TextStyle(
                    fontSize: 14,
                    fontWeight: selected ? FontWeight.w700 : FontWeight.w500,
                    color: selected ? brandBlue : mutedInk,
                  ),
                ),
              ),
            ],
          ),
        ),
      ),
    );
    return Semantics(
      button: true,
      selected: selected,
      label: '切换游戏 $label',
      child: AnimatedContainer(
        duration: motionDuration(context, 160),
        decoration: BoxDecoration(
          boxShadow: selected
              ? [
                  BoxShadow(
                    color: const Color(0xFF3162D8).withValues(alpha: .10),
                    blurRadius: 10,
                    offset: const Offset(0, 2),
                  ),
                ]
              : null,
          borderRadius: BorderRadius.circular(14),
        ),
        child: content,
      ),
    );
  }
}

class _AccountPicker extends StatelessWidget {
  const _AccountPicker({
    required this.state,
    required this.choices,
    required this.selected,
  });
  final AppState state;
  final List<Map<String, dynamic>> choices;
  final Map<String, dynamic>? selected;

  @override
  Widget build(BuildContext context) {
    final active = selected != null;
    final display = active
        ? _displayFor(state.selectedAccount ?? selected!)
        : null;
    final disabled = state.chatting || state.busy;
    return Material(
      color: Colors.white,
      borderRadius: BorderRadius.circular(20),
      clipBehavior: Clip.antiAlias,
      child: InkWell(
        key: const ValueKey('account-picker'),
        onTap: disabled ? null : () => _openSheet(context),
        splashColor: brandBlue.withValues(alpha: .07),
        highlightColor: Colors.transparent,
        child: Container(
          padding: const EdgeInsets.fromLTRB(12, 12, 14, 12),
          decoration: BoxDecoration(
            borderRadius: BorderRadius.circular(20),
            border: Border.all(
              color: active
                  ? brandBlue.withValues(alpha: .16)
                  : const Color(0xFFE3E9F3),
            ),
          ),
          child: Row(
            children: [
              _AccountAvatar(
                label: display?.name ?? '?',
                active: active,
              ),
              const SizedBox(width: 12),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Text(
                      active
                          ? (display?.name ?? '已选账号')
                          : '选择要查看的账号',
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: TextStyle(
                        fontSize: 15,
                        fontWeight: FontWeight.w700,
                        color: active ? ink : ink,
                      ),
                    ),
                    const SizedBox(height: 4),
                    Text(
                      display?.subtitle ??
                          '共 ${choices.length} 个账号 · 数据仅在手机本地合并展示',
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: const TextStyle(
                        fontSize: 12,
                        color: mutedInk,
                        height: 1.3,
                      ),
                    ),
                  ],
                ),
              ),
              const SizedBox(width: 8),
              Container(
                width: 32,
                height: 32,
                decoration: const BoxDecoration(
                  color: Color(0xFFF1F5FE),
                  shape: BoxShape.circle,
                ),
                child: Icon(
                  Icons.keyboard_arrow_down_rounded,
                  color: active ? brandBlue : mutedInk,
                  size: 21,
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }

  _AccountDisplay _displayFor(Map<String, dynamic> account) {
    final cluster = state.effectiveAccount ?? account;
    final server = cluster['serverId'];
    final playerId = cluster['playerId'];
    final title = state.choiceTitle(account);
    final hasName = title != 'UID $playerId';
    final parts = <String>[
      if (server is String && server.isNotEmpty) '区服 $server',
      if (server is! String && hasName) '角色档案已同步',
      'UID $playerId',
    ];
    return _AccountDisplay(
      name: hasName ? title : 'UID $playerId',
      subtitle: parts.join(' · '),
      account: cluster,
    );
  }

  void _openSheet(BuildContext context) {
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
      builder: (sheetContext) => _AccountSheet(state: state, choices: choices),
    );
  }
}

class _AccountDisplay {
  const _AccountDisplay({
    required this.name,
    required this.subtitle,
    required this.account,
  });
  final String name;
  final String subtitle;
  final Map<String, dynamic> account;
}

class _AccountSheet extends StatelessWidget {
  const _AccountSheet({required this.state, required this.choices});
  final AppState state;
  final List<Map<String, dynamic>> choices;

  @override
  Widget build(BuildContext context) {
    final selectedKey = state.selectedChoiceKey;
    final gameName = state.selectedGame?['name'] as String? ?? '账号';
    return ListView(
      shrinkWrap: true,
      padding: const EdgeInsets.fromLTRB(20, 2, 20, 24),
      children: [
        Row(
          children: [
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text('选择账号', style: Theme.of(context).textTheme.headlineMedium),
                  const SizedBox(height: 4),
                  Text('$gameName · ${choices.length} 个账号',
                      style: Theme.of(context).textTheme.bodySmall),
                ],
              ),
            ),
            IconButton(
              tooltip: '关闭',
              onPressed: () => Navigator.of(context).pop(),
              icon: const Icon(Icons.close_rounded),
            ),
          ],
        ),
        const SizedBox(height: 16),
        for (final account in choices) ...[
          _AccountChoiceTile(
            key: ValueKey('account-choice-${account['key']}'),
            state: state,
            account: account,
            selected: account['key'] == selectedKey,
            onTap: () {
              state.selectAccount(account['key'] as String);
              Navigator.of(context).pop();
            },
          ),
          const SizedBox(height: 10),
        ],
        const SizedBox(height: 6),
        const Text(
          '同一角色仅显示一次。旧版快照里拆分的角色、每日、抽卡、挑战与时长会在手机本地合并展示，切换账号不会改写桌面数据。',
          style: TextStyle(fontSize: 12, height: 1.5, color: mutedInk),
        ),
      ],
    );
  }
}

class _AccountChoiceTile extends StatelessWidget {
  const _AccountChoiceTile({
    super.key,
    required this.state,
    required this.account,
    required this.selected,
    required this.onTap,
  });
  final AppState state;
  final Map<String, dynamic> account;
  final bool selected;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final matchingCluster = state.effectiveAccountFor(account);
    final displayName = state.choiceTitle(account);
    final server = matchingCluster['serverId'];
    final sections = const ['roles', 'daily', 'challenges', 'gacha', 'playTime']
        .where((k) => matchingCluster[k] is Map && (matchingCluster[k] as Map)['status'] == 'available')
        .length;
    final subtitle = [
      if (server is String && server.isNotEmpty) '区服 $server',
      'UID ${account['playerId']}',
      '已同步 $sections/5 项',
    ].join(' · ');
    return Material(
      color: selected ? const Color(0xFFF0F5FF) : Colors.white,
      borderRadius: BorderRadius.circular(18),
      clipBehavior: Clip.antiAlias,
      child: InkWell(
        onTap: onTap,
        splashColor: brandBlue.withValues(alpha: .07),
        child: Container(
          padding: const EdgeInsets.all(14),
          decoration: BoxDecoration(
            borderRadius: BorderRadius.circular(18),
            border: Border.all(
              color: selected
                  ? brandBlue.withValues(alpha: .45)
                  : const Color(0xFFE8EDF5),
              width: selected ? 1.4 : 1,
            ),
          ),
          child: Row(
            children: [
              _AccountAvatar(label: displayName, active: selected),
              const SizedBox(width: 13),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      displayName,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: const TextStyle(
                        fontSize: 15,
                        fontWeight: FontWeight.w700,
                        color: ink,
                      ),
                    ),
                    const SizedBox(height: 4),
                    Text(
                      subtitle,
                      maxLines: 2,
                      overflow: TextOverflow.ellipsis,
                      style: const TextStyle(
                        fontSize: 12,
                        color: mutedInk,
                        height: 1.4,
                      ),
                    ),
                  ],
                ),
              ),
              const SizedBox(width: 8),
              Icon(
                selected
                    ? Icons.check_circle_rounded
                    : Icons.radio_button_unchecked_rounded,
                color: selected ? brandBlue : const Color(0xFFB7C2D3),
                size: 23,
              ),
            ],
          ),
        ),
      ),
    );
  }

}

class _AccountAvatar extends StatelessWidget {
  const _AccountAvatar({required this.label, required this.active});
  final String label;
  final bool active;

  @override
  Widget build(BuildContext context) {
    final initial = label.trim().isEmpty ? '?' : label.trim().characters.first;
    return Container(
      width: 44,
      height: 44,
      alignment: Alignment.center,
      decoration: BoxDecoration(
        shape: BoxShape.circle,
        gradient: LinearGradient(
          begin: Alignment.topLeft,
          end: Alignment.bottomRight,
          colors: active
              ? const [Color(0xFF4C7DF0), Color(0xFF2E5BD1)]
              : const [Color(0xFFEAF0FF), Color(0xFFDCE6FF)],
        ),
      ),
      child: Text(
        initial,
        style: TextStyle(
          fontSize: 18,
          fontWeight: FontWeight.w800,
          color: active ? Colors.white : brandBlue,
        ),
      ),
    );
  }
}
