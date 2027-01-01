// ignore: deprecated_member_use
import 'package:flutter/material.dart';

const ink = Color(0xFF17212E);
const mutedInk = Color(0xFF647184);
const brandBlue = Color(0xFF3162D8);
const pageBackground = Color(0xFFF7F9FC);

Duration motionDuration(BuildContext context, [int milliseconds = 240]) =>
    MediaQuery.disableAnimationsOf(context)
    ? Duration.zero
    : Duration(milliseconds: milliseconds);

class PressScale extends StatefulWidget {
  const PressScale({super.key, required this.child});
  final Widget child;

  @override
  State<PressScale> createState() => _PressScaleState();
}

class _PressScaleState extends State<PressScale> {
  bool _pressed = false;

  @override
  Widget build(BuildContext context) => Listener(
    onPointerDown: (_) => setState(() => _pressed = true),
    onPointerUp: (_) => setState(() => _pressed = false),
    onPointerCancel: (_) => setState(() => _pressed = false),
    child: AnimatedScale(
      scale: _pressed && !MediaQuery.disableAnimationsOf(context) ? .975 : 1,
      duration: motionDuration(context, 120),
      curve: Curves.easeOut,
      child: widget.child,
    ),
  );
}

class MotionEntry extends StatelessWidget {
  const MotionEntry({super.key, required this.child});
  final Widget child;

  @override
  Widget build(BuildContext context) => TweenAnimationBuilder<double>(
    tween: Tween(begin: 0, end: 1),
    duration: motionDuration(context),
    curve: Curves.easeOutCubic,
    builder: (context, value, child) => Opacity(
      opacity: value,
      child: Transform.translate(
        offset: Offset(0, (1 - value) * 12),
        child: child,
      ),
    ),
    child: child,
  );
}

class SurfaceCard extends StatelessWidget {
  const SurfaceCard({
    super.key,
    required this.child,
    this.color = Colors.white,
    this.padding = const EdgeInsets.all(20),
    this.onTap,
  });
  final Widget child;
  final Color color;
  final EdgeInsetsGeometry padding;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final card = Material(
      color: color,
      borderRadius: BorderRadius.circular(24),
      clipBehavior: Clip.antiAlias,
      child: InkWell(
        onTap: onTap,
        splashColor: brandBlue.withValues(alpha: .07),
        highlightColor: Colors.transparent,
        child: Padding(padding: padding, child: child),
      ),
    );
    return onTap == null ? card : PressScale(child: card);
  }
}

class SectionHeading extends StatelessWidget {
  const SectionHeading({
    super.key,
    required this.title,
    this.caption,
    this.action,
  });
  final String title;
  final String? caption;
  final Widget? action;

  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.only(top: 8, bottom: 14),
    child: Row(
      children: [
        Expanded(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(title, style: Theme.of(context).textTheme.titleLarge),
              if (caption != null) ...[
                const SizedBox(height: 4),
                Text(caption!, style: Theme.of(context).textTheme.bodySmall),
              ],
            ],
          ),
        ),
        ?action,
      ],
    ),
  );
}

class EmptyPanel extends StatelessWidget {
  const EmptyPanel({
    super.key,
    required this.icon,
    required this.title,
    required this.description,
    this.action,
  });
  final IconData icon;
  final String title;
  final String description;
  final Widget? action;

  @override
  Widget build(BuildContext context) => SurfaceCard(
    child: Column(
      children: [
        const SizedBox(height: 12),
        Container(
          width: 64,
          height: 64,
          decoration: BoxDecoration(
            color: const Color(0xFFEDF2FF),
            borderRadius: BorderRadius.circular(22),
          ),
          child: Icon(icon, color: brandBlue, size: 30),
        ),
        const SizedBox(height: 20),
        Text(
          title,
          textAlign: TextAlign.center,
          style: Theme.of(context).textTheme.titleMedium,
        ),
        const SizedBox(height: 8),
        Text(
          description,
          textAlign: TextAlign.center,
          style: Theme.of(context).textTheme.bodyMedium,
        ),
        if (action != null) ...[const SizedBox(height: 22), action!],
        const SizedBox(height: 12),
      ],
    ),
  );
}

class StatusPill extends StatelessWidget {
  const StatusPill({super.key, required this.label, this.active = false});
  final String label;
  final bool active;

  @override
  Widget build(BuildContext context) => Container(
    padding: const EdgeInsets.symmetric(horizontal: 11, vertical: 6),
    decoration: BoxDecoration(
      color: active ? const Color(0xFFEAF0FF) : const Color(0xFFF0F2F5),
      borderRadius: BorderRadius.circular(20),
    ),
    child: Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        Container(
          width: 5,
          height: 5,
          decoration: BoxDecoration(
            shape: BoxShape.circle,
            color: active ? brandBlue : mutedInk,
          ),
        ),
        const SizedBox(width: 6),
        Text(
          label,
          style: TextStyle(
            fontSize: 11,
            fontWeight: FontWeight.w600,
            color: active ? brandBlue : mutedInk,
          ),
        ),
      ],
    ),
  );
}

class ActionButton extends StatelessWidget {
  const ActionButton({
    super.key,
    required this.label,
    required this.icon,
    required this.onPressed,
    this.tonal = false,
  });
  final String label;
  final IconData icon;
  final VoidCallback? onPressed;
  final bool tonal;

  @override
  Widget build(BuildContext context) => PressScale(
    child: tonal
        ? FilledButton.tonalIcon(
            onPressed: onPressed,
            icon: Icon(icon, size: 19),
            label: Text(label),
          )
        : FilledButton.icon(
            onPressed: onPressed,
            icon: Icon(icon, size: 19),
            label: Text(label),
          ),
  );
}

String displayTime(Object? value) {
  if (value == null) return '时间未提供';
  final date = DateTime.tryParse(value.toString())?.toLocal();
  if (date == null) return value.toString();
  String two(int number) => number.toString().padLeft(2, '0');
  return '${date.month}月${date.day}日 ${two(date.hour)}:${two(date.minute)}';
}

String fieldLabel(String key) =>
    const {
      'name': '名称',
      'roleName': '角色',
      'id': '编号',
      'roleId': '角色编号',
      'level': '等级',
      'rank': '阶级',
      'rarity': '稀有度',
      'quality': '品质',
      'weapon': '武器',
      'weaponName': '武器',
      'weaponId': '武器编号',
      'weaponType': '武器类型',
      'weaponTypeId': '武器类型编号',
      'weaponTypeName': '武器类型',
      'weaponStarLevel': '武器星级',
      'weaponIcon': '武器图标',
      'weaponEffectName': '武器效果',
      'weapons': '武器',
      'echoes': '声骸',
      'echo': '声骸',
      'skills': '技能',
      'skill': '技能',
      'skillList': '技能',
      'chain': '共鸣链',
      'chains': '共鸣链',
      'chainUnlockNum': '已激活共鸣链',
      'chainList': '共鸣链',
      'order': '序号',
      'unlocked': '已解锁',
      'equipments': '装备',
      'equipment': '装备',
      'resonance': '共鸣',
      'fetter': '合鸣效果',
      'phantom': '声骸',
      'phantomList': '声骸',
      'phantomData': '声骸数据',
      'equipPhantomList': '已装备声骸',
      'phantomProp': '声骸信息',
      'phantomId': '声骸编号',
      'cost': '声骸费用',
      'fetterDetail': '合鸣效果',
      'mainProps': '主词条',
      'subProps': '副词条',
      'valid': '有效词条',
      'num': '数量',
      'groupId': '分组编号',
      'element': '属性',
      'elementName': '属性',
      'attributes': '属性',
      'roleAttributeList': '角色属性',
      'attributeId': '属性编号',
      'attributeName': '属性名称',
      'attributeValue': '属性数值',
      'attributeType': '属性类型',
      'sort': '排序',
      'role': '角色信息',
      'roleIconUrl': '角色图标',
      'rolePicUrl': '角色立绘',
      'breach': '突破等级',
      'starLevel': '星级',
      'type': '类型',
      'attack': '攻击',
      'defense': '防御',
      'hp': '生命',
      'crit': '暴击',
      'critDamage': '暴击伤害',
      'value': '数值',
      'max': '上限',
      'current': '当前',
      'total': '总计',
      'stamina': '体力',
      'energy': '体力',
      'waveplate': '结晶波片',
      'serum': '血清',
      'activity': '活跃度',
      'daily': '每日数据',
      'gacha': '抽卡记录',
      'challenges': '挑战',
      'playtime': '游玩时长',
      'playTime': '游玩时长',
      'minutes': '分钟',
      'count': '数量',
      'score': '评分',
      'title': '名称',
      'description': '说明',
      'source': '来源',
      'capturedAt': '采集时间',
      'updatedAt': '更新时间',
      'reason': '说明',
      'status': '状态',
      'available': '可用',
      'unavailable': '暂无数据',
      'progress': '进度',
      'server': '服务器',
      'accountId': '账号编号',
      'uid': '游戏 UID',
      'gameId': '游戏',
      'duration': '时长',
      'data': '数据',
      'roles': '角色',
      'details': '养成详情',
      'detail': '养成详情',
      'metrics': '资源明细',
      'totalPulls': '累计抽数',
      'lastPullAt': '最近抽卡时间',
      'pools': '各卡池统计',
      'poolType': '卡池类型',
      'fiveStarCount': '五星数量',
      'fourStarCount': '四星数量',
      'records': '记录',
      'resourceId': '资源编号',
      'time': '时间',
      'sessionCount': '游戏次数',
      'totalSeconds': '总时长（秒）',
      'firstSessionAt': '首次游玩',
      'lastSessionAt': '最近游玩',
      'mode': '玩法',
      'seasonEndAt': '赛季结束',
      'unit': '单位',
      'refreshAt': '恢复时间',
      'resonLevel': '谐振等级',
      'overRunLevel': '超频等级',
      'body': '机体',
      'bodyId': '机体编号',
      'bodyName': '机体名称',
      'effect': '效果',
      'grade': '品阶',
      'fightAbility': '战力',
      'career': '职业',
      'character': '角色详情',
      'show': '可显示',
      'isOpen': '已开放',
      'isUnlock': '已解锁',
      'partner': '辅助机',
      'chipSuitList': '意识套装',
      'weaponInfo': '武器详情',
      'resonanceList': '共鸣属性',
    }[key] ??
    key;

class DataFields extends StatelessWidget {
  const DataFields({super.key, required this.value, this.depth = 0});
  final Object? value;
  final int depth;

  @override
  Widget build(BuildContext context) {
    if (value == null) {
      return const Text('未提供', style: TextStyle(color: mutedInk));
    }
    if (value is Map) {
      final entries = (value as Map).entries
          .where(
            (entry) => ![
              'icon',
              'iconUrl',
              'weaponIcon',
              'imageUrl',
              'avatar',
              'avatarUrl',
              'portrait',
              'portraitUrl',
            ].contains(entry.key.toString()),
          )
          .toList();
      if (entries.isEmpty) return const Text('暂无明细');
      return Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: entries.map((entry) {
          final key = entry.key.toString();
          final nested = entry.value is Map || entry.value is List;
          return Padding(
            padding: const EdgeInsets.symmetric(vertical: 7),
            child: nested
                ? Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      Text(
                        fieldLabel(key),
                        style: const TextStyle(
                          fontSize: 13,
                          fontWeight: FontWeight.w600,
                          color: ink,
                        ),
                      ),
                      const SizedBox(height: 8),
                      Container(
                        padding: const EdgeInsets.all(12),
                        decoration: BoxDecoration(
                          color: depth.isEven
                              ? const Color(0xFFF5F7FB)
                              : Colors.white,
                          borderRadius: BorderRadius.circular(14),
                        ),
                        child: DataFields(value: entry.value, depth: depth + 1),
                      ),
                    ],
                  )
                : Row(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Expanded(
                        flex: 4,
                        child: Text(
                          fieldLabel(key),
                          style: const TextStyle(fontSize: 13, color: mutedInk),
                        ),
                      ),
                      const SizedBox(width: 14),
                      Expanded(
                        flex: 6,
                        child: Text(
                          _scalar(entry.value),
                          textAlign: TextAlign.end,
                          style: const TextStyle(fontSize: 13, color: ink),
                        ),
                      ),
                    ],
                  ),
          );
        }).toList(),
      );
    }
    if (value is List) {
      final values = value as List;
      if (values.isEmpty) return const Text('暂无记录');
      return Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          for (var i = 0; i < values.length; i++) ...[
            if (i > 0) const Divider(height: 24),
            DataFields(value: values[i], depth: depth + 1),
          ],
        ],
      );
    }
    return Text(_scalar(value));
  }

  String _scalar(Object? data) => switch (data) {
    null => '未提供',
    true => '是',
    false => '否',
    _ => data.toString(),
  };
}
