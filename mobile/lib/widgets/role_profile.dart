// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import '../services/game_images.dart';
import '../services/snapshot_summary.dart';
import 'companion_widgets.dart';
import 'game_art.dart';

/// Light "one-page" profile for a Wuthering Waves resonators.
/// Layout inspiration: character illustration + key stats on top, then weapon,
/// skills, chain and echo cards arranged around the panel. Colors intentionally
/// follow McKuro Companion's existing light plue-and-white design system.
class WavesRoleProfile extends StatelessWidget {
  const WavesRoleProfile({
    super.key,
    required this.role,
    this.capturedAt,
    this.sourceNote,
    this.onGuide,
  });
  final Map<String, dynamic> role;
  final Object? capturedAt;
  final String? sourceNote;
  final VoidCallback? onGuide;

  @override
  Widget build(BuildContext context) {
    final weapon = role['weapon'];
    final weaponInner = weapon is Map
        ? (weapon['weapon'] is Map ? weapon['weapon'] as Map : weapon)
        : null;
    final weaponName = weaponInner?['weaponName'] ?? weaponInner?['name'] ?? role['weaponName'];
    final weaponIcon = profileImage(
      weaponInner?['weaponIcon'] ?? weaponInner?['iconUrl'] ?? role['weaponIcon'],
      'weapon_icon',
    );
    final echoes = <Map<String, dynamic>>[];
    if (role['echoes'] case final List list) {
      for (final item in list) {
        if (item is Map) echoes.add(Map<String, dynamic>.from(item));
      }
    }
    final skills = <Map<String, dynamic>>[];
    if (role['skills'] case final List list) {
      for (final item in list) {
        if (item is Map) skills.add(Map<String, dynamic>.from(item));
      }
    }
    final chains = <Map<String, dynamic>>[];
    if (role['chains'] case final List list) {
      for (final item in list) {
        if (item is Map) chains.add(Map<String, dynamic>.from(item));
      }
    }
    final attrs = <Map<String, dynamic>>[];
    if (role['attributes'] case final List list) {
      for (final item in list) {
        if (item is Map) attrs.add(Map<String, dynamic>.from(item));
      }
    }
    final detailKeys = Map<String, dynamic>.from(role)
      ..removeWhere(
        (key, _) => const {
          'name',
          'iconUrl',
          'picUrl',
          'level',
          'element',
          'rarity',
          'weapon',
          'echoes',
          'skills',
          'chains',
          'attributes',
          'attributeId',
        }.contains(key),
      );
    final view = RoleProfileView(
      role: role,
      weapon: weapon,
      weaponName: weaponName is String && weaponName.isNotEmpty ? weaponName : null,
      weaponIcon: weaponIcon,
      echoes: echoes,
      skills: skills,
      chains: chains,
      attributes: attrs,
    );
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        _ProfileHero(view: view, onGuide: onGuide),
        const SizedBox(height: 12),
        _ProfileMeta(capturedAt: capturedAt, sourceNote: sourceNote, onGuide: onGuide),
        if (weaponName is String && weaponName.isNotEmpty) ...[
          _WeaponRow(view: view),
          const SizedBox(height: 12),
        ],
        if (skills.isNotEmpty) ...[
          _SkillsPanel(view: view),
          const SizedBox(height: 12),
        ],
        if (chains.isNotEmpty) ...[
          _ChainsPanel(view: view),
          const SizedBox(height: 12),
        ],
        if (echoes.isNotEmpty) ...[
          _EchoGrid(view: view),
          const SizedBox(height: 12),
        ],
        if (attrs.isNotEmpty) ...[
          _AttributesPanel(view: view),
          const SizedBox(height: 12),
        ],
        if (detailKeys.isNotEmpty)
          _DetailFallback(detailKeys: detailKeys),
      ],
    );
  }
}

class RoleProfileView {
  const RoleProfileView({
    required this.role,
    required this.weapon,
    required this.weaponName,
    required this.weaponIcon,
    required this.echoes,
    required this.skills,
    required this.chains,
    required this.attributes,
  });
  final Map<String, dynamic> role;
  final Object? weapon;
  final String? weaponName;
  final String? weaponIcon;
  final List<Map<String, dynamic>> echoes;
  final List<Map<String, dynamic>> skills;
  final List<Map<String, dynamic>> chains;
  final List<Map<String, dynamic>> attributes;
}

class _ProfileHero extends StatelessWidget {
  const _ProfileHero({required this.view, this.onGuide});
  final RoleProfileView view;
  final VoidCallback? onGuide;

  @override
  Widget build(BuildContext context) {
    final role = view.role;
    final name = role['name'] as String? ?? '角色';
    final picUrl = profileImage(role['picUrl'], 'role_pic');
    final iconUrl = profileImage(role['iconUrl'], 'role_icon');
    final element = role['element'] as String?;
    final attrId = role['attributeId'] is int ? role['attributeId'] as int : _elementId(element);
    final level = role['level'];
    final rarity = role['rarity'];
    final parsedAttrs = view.attributes
        .map(
          (a) => {
            'attributeName': a['attributeName']?.toString() ?? '',
            'attributeValue': a['attributeValue']?.toString() ?? '',
            'iconUrl': a['iconUrl'],
          },
        )
        .toList();
    final keyAttrs = keyStats(parsedAttrs, 6);
    final accent = _elementColor(attrId);
    return Container(
      key: const ValueKey('role-profile-hero'),
      clipBehavior: Clip.antiAlias,
      decoration: BoxDecoration(
        borderRadius: BorderRadius.circular(26),
        gradient: LinearGradient(
          begin: Alignment.topLeft,
          end: Alignment.bottomRight,
          colors: [
            Color.lerp(Colors.white, accent, .12)!,
            const Color(0xFFF3F7FF),
            Color.lerp(Colors.white, accent, .22)!,
          ],
          stops: const [0, .52, 1],
        ),
        border: Border.all(color: Color.lerp(Colors.white, accent, .28)!),
        boxShadow: [
          BoxShadow(
            color: const Color(0xFF2A4C94).withValues(alpha: .09),
            blurRadius: 24,
            offset: const Offset(0, 8),
          ),
        ],
      ),
      child: Stack(
        children: [
          Positioned(
            right: -20,
            top: -20,
            child: Container(
              width: 190,
              height: 190,
              decoration: BoxDecoration(
                shape: BoxShape.circle,
                gradient: RadialGradient(
                  colors: [
                    accent.withValues(alpha: .20),
                    accent.withValues(alpha: 0),
                  ],
                ),
              ),
            ),
          ),
          // 库街区立绘是 1029x720 横向画布（人物在右侧），用整卡高度等比放大
          // 直接锚定到角色卡片 Stack 的右下角，左侧透明区自然裁掉。
          Positioned.fill(
            child: LayoutBuilder(
              builder: (context, artBox) {
                final imageHeight = artBox.maxHeight * 0.88;
                return Align(
                  alignment: Alignment.bottomRight,
                  child: IgnorePointer(
                    child: SizedBox(
                      key: const ValueKey('role-hero-artwork'),
                      height: imageHeight,
                      width: imageHeight * (1029 / 720),
                      child: _RoleArtwork(
                        name: name,
                        url: picUrl,
                        iconUrl: iconUrl,
                        artHeight: imageHeight,
                      ),
                    ),
                  ),
                );
              },
            ),
          ),
          Padding(
            padding: const EdgeInsets.fromLTRB(18, 18, 8, 18),
            child: LayoutBuilder(
              builder: (context, box) {
                final narrow = box.maxWidth < 310;
                // 左侧信息列收窄到 46%，给右侧人物立绘留出完整空间。
                final infoWidth = box.maxWidth * (narrow ? .48 : .46);
                return ConstrainedBox(
                      constraints: BoxConstraints(minHeight: narrow ? 178 : 196),
                      child: SizedBox(
                        width: infoWidth,
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Row(
                              children: [
                                _RoleAvatarBadge(
                                  name: name,
                                  url: iconUrl,
                                  accent: accent,
                                ),
                                const SizedBox(width: 10),
                                Expanded(
                                  child: Text(
                                    name,
                                    maxLines: 2,
                                    overflow: TextOverflow.ellipsis,
                                    style: const TextStyle(
                                      fontSize: 20,
                                      height: 1.2,
                                      fontWeight: FontWeight.w800,
                                      color: ink,
                                    ),
                                  ),
                                ),
                              ],
                            ),
                            const SizedBox(height: 7),
                            Wrap(
                              spacing: 5,
                              runSpacing: 5,
                              crossAxisAlignment: WrapCrossAlignment.center,
                              children: [
                                _MiniBadge(
                                  label: level == null ? 'Lv. —' : 'Lv. $level',
                                  color: ink,
                                ),
                                if (rarity is int && rarity > 0)
                                  _MiniBadge(label: '$rarity 星', color: const Color(0xFFB07A12)),
                                if (element != null && element.isNotEmpty)
                                  _ElementBadge(label: element, id: attrId),
                              ],
                            ),
                            const SizedBox(height: 10),
                            for (final attr in keyAttrs)
                              Padding(
                                padding: const EdgeInsets.only(bottom: 5),
                                child: _KeyStatRow(
                                  label: attr['attributeName']!,
                                  value: attr['attributeValue']!,
                                  iconUrl: profileImage(attr['iconUrl'], 'role_attribute_icon'),
                                  tint: accent,
                                ),
                              ),
                            if (keyAttrs.isEmpty)
                              Text(
                                '属性明细尚未同步',
                                style: TextStyle(
                                  fontSize: 12,
                                  color: mutedInk.withValues(alpha: .9),
                                ),
                              ),
                          ],
                        ),
                      ),
                );
              },
            ),
          ),
        ],
      ),
    );
  }
}

class _RoleArtwork extends StatelessWidget {
  const _RoleArtwork({
    required this.name,
    required this.url,
    required this.iconUrl,
    this.artHeight,
  });
  final String name;
  final String? url;
  final String? iconUrl;
  final double? artHeight;

  @override
  Widget build(BuildContext context) {
    if (url != null) {
      // 外层 SizedBox 已按 1029:720 锁定比例，Image 完整铺在这个画布盒内，
      // 人物底边与画幅右边缘分别对齐卡片右下角。
      final h = artHeight ?? 300;
      return SizedBox(
        width: h * (1029 / 720),
        height: h,
        child: Image.network(
          url!,
          key: ValueKey(url!),
          fit: BoxFit.contain,
          alignment: Alignment.bottomRight,
          semanticLabel: '$name 立绘',
          excludeFromSemantics: true,
          errorBuilder: (_, _, _) => _fallback(),
        ),
      );
    }
    return _fallback();
  }

  Widget _fallback() {
    if (iconUrl != null) {
      return Align(
        alignment: Alignment.bottomRight,
        child: Padding(
          padding: const EdgeInsets.only(right: 12, bottom: 8),
          child: SizedBox(
            width: 112,
            height: 112,
            child: Image.network(
              iconUrl!,
              key: ValueKey(iconUrl!),
              fit: BoxFit.contain,
              excludeFromSemantics: true,
              errorBuilder: (_, _, _) => const _ArtFallback(),
            ),
          ),
        ),
      );
    }
    return const _ArtFallback();
  }
}

class _ArtFallback extends StatelessWidget {
  const _ArtFallback();

  @override
  Widget build(BuildContext context) => Align(
    alignment: Alignment.bottomRight,
    child: Padding(
      padding: const EdgeInsets.only(right: 14, bottom: 8),
      child: Container(
        width: 108,
        height: 128,
        decoration: BoxDecoration(
          color: const Color(0xFFDCE8FF).withValues(alpha: .8),
          borderRadius: BorderRadius.circular(28),
        ),
        child: const Icon(Icons.person_rounded, color: brandBlue, size: 56),
      ),
    ),
  );
}

class _RoleAvatarBadge extends StatelessWidget {
  const _RoleAvatarBadge({required this.name, required this.url, required this.accent});
  final String name;
  final String? url;
  final Color accent;

  @override
  Widget build(BuildContext context) {
    return Container(
      width: 40,
      height: 40,
      clipBehavior: Clip.antiAlias,
      decoration: BoxDecoration(
        shape: BoxShape.circle,
        color: Colors.white,
        border: Border.all(color: accent.withValues(alpha: .42), width: 2),
      ),
      child: url != null
          ? Image.network(
              url!,
              key: ValueKey(url!),
              fit: BoxFit.cover,
              excludeFromSemantics: true,
              errorBuilder: (_, _, _) => const Icon(Icons.person_rounded, color: brandBlue, size: 23),
            )
          : const Icon(Icons.person_rounded, color: brandBlue, size: 23),
    );
  }
}

class _MiniBadge extends StatelessWidget {
  const _MiniBadge({required this.label, required this.color});
  final String label;
  final Color color;

  @override
  Widget build(BuildContext context) => Container(
    padding: const EdgeInsets.symmetric(horizontal: 7, vertical: 3),
    decoration: BoxDecoration(
      color: Colors.white.withValues(alpha: .86),
      borderRadius: BorderRadius.circular(8),
      border: Border.all(color: color.withValues(alpha: .22)),
    ),
    child: Text(
      label,
      style: TextStyle(fontSize: 11, height: 1.2, fontWeight: FontWeight.w700, color: color),
    ),
  );
}

class _ElementBadge extends StatelessWidget {
  const _ElementBadge({required this.label, required this.id});
  final String label;
  final int? id;

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 7, vertical: 3),
      decoration: BoxDecoration(
        color: Colors.white.withValues(alpha: .86),
        borderRadius: BorderRadius.circular(8),
        border: Border.all(color: _elementColor(id).withValues(alpha: .28)),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          if (id != null && id! >= 1 && id! <= 6)
            Image.asset(
              'assets/attr/$id.png',
              width: 14,
              height: 14,
              excludeFromSemantics: true,
              errorBuilder: (_, _, _) => const SizedBox.shrink(),
            ),
          if (id != null && id! >= 1 && id! <= 6) const SizedBox(width: 3),
          Text(
            label,
            style: TextStyle(fontSize: 11, height: 1.2, fontWeight: FontWeight.w700, color: _elementText(id)),
          ),
        ],
      ),
    );
  }
}

class _KeyStatRow extends StatelessWidget {
  const _KeyStatRow({
    required this.label,
    required this.value,
    required this.iconUrl,
    required this.tint,
  });
  final String label;
  final String value;
  final String? iconUrl;
  final Color tint;

  @override
  Widget build(BuildContext context) {
    return Row(
      children: [
        Container(
          width: 3,
          height: 13,
          decoration: BoxDecoration(
            color: tint.withValues(alpha: .72),
            borderRadius: BorderRadius.circular(2),
          ),
        ),
        const SizedBox(width: 6),
        if (iconUrl != null) ...[
          Image.network(
            iconUrl!,
            width: 15,
            height: 15,
            fit: BoxFit.contain,
            excludeFromSemantics: true,
            errorBuilder: (_, _, _) => const SizedBox.shrink(),
          ),
          const SizedBox(width: 3),
        ],
        Flexible(
          child: Text(
            label,
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: const TextStyle(fontSize: 11.5, height: 1.3, color: Color(0xFF526075)),
          ),
        ),
        const SizedBox(width: 6),
        Text(
          value,
          style: const TextStyle(fontSize: 14, height: 1.3, fontWeight: FontWeight.w800, color: ink),
        ),
      ],
    );
  }
}

class _ProfileMeta extends StatelessWidget {
  const _ProfileMeta({
    required this.capturedAt,
    required this.sourceNote,
    required this.onGuide,
  });
  final Object? capturedAt;
  final String? sourceNote;
  final VoidCallback? onGuide;

  @override
  Widget build(BuildContext context) {
    final guideLabel = Row(
      mainAxisSize: MainAxisSize.min,
      children: const [
        Icon(Icons.menu_book_rounded, size: 17),
        SizedBox(width: 5),
        Text('配队与养成攻略'),
      ],
    );
    return SurfaceCard(
      padding: const EdgeInsets.fromLTRB(16, 12, 14, 12),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              const Icon(Icons.schedule_rounded, size: 16, color: mutedInk),
              const SizedBox(width: 8),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      '区块最近更新 ${displayTime(capturedAt)}',
                      style: const TextStyle(fontSize: 12, color: ink, fontWeight: FontWeight.w600),
                    ),
                    if (sourceNote != null) ...[
                      const SizedBox(height: 3),
                      Text(
                        sourceNote!,
                        style: const TextStyle(fontSize: 11, height: 1.4, color: mutedInk),
                      ),
                    ],
                  ],
                ),
              ),
            ],
          ),
          if (onGuide != null) ...[
            const SizedBox(height: 10),
            PressScale(
              child: FilledButton.tonal(
                onPressed: onGuide,
                style: FilledButton.styleFrom(
                  minimumSize: const Size(44, 40),
                  padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
                  textStyle: const TextStyle(
                    fontSize: 12.5,
                    fontWeight: FontWeight.w700,
                  ),
                ),
                child: guideLabel,
              ),
            ),
          ],
        ],
      ),
    );
  }
}

class _WeaponRow extends StatelessWidget {
  const _WeaponRow({required this.view});
  final RoleProfileView view;

  @override
  Widget build(BuildContext context) {
    final weapon = view.weapon;
    final inner = weapon is Map
        ? (weapon['weapon'] is Map ? weapon['weapon'] as Map : weapon)
        : null;
    final level = weapon is Map ? (weapon['level'] ?? inner?['level']) : inner?['level'];
    final reson = weapon is Map ? (weapon['resonLevel'] ?? weapon['overRunLevel']) : inner?['resonLevel'];
    final star = inner?['weaponStarLevel'];
    return SurfaceCard(
      padding: const EdgeInsets.all(16),
      child: Row(
        children: [
          GameArt(
            kind: ArtKind.weapon,
            name: view.weaponName!,
            url: view.weaponIcon,
            size: 72,
          ),
          const SizedBox(width: 14),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  children: [
                    const Icon(Icons.gps_fixed_rounded, color: brandBlue, size: 16),
                    const SizedBox(width: 5),
                    Text(
                      '当前武器',
                      style: TextStyle(
                        fontSize: 12,
                        fontWeight: FontWeight.w700,
                        color: brandBlue.withValues(alpha: .85),
                      ),
                    ),
                  ],
                ),
                const SizedBox(height: 5),
                Text(
                  view.weaponName!,
                  style: Theme.of(context).textTheme.titleMedium?.copyWith(
                        fontWeight: FontWeight.w800,
                        color: ink,
                      ),
                ),
                const SizedBox(height: 6),
                Wrap(
                  spacing: 6,
                  runSpacing: 5,
                  children: [
                    if (level != null)
                      _SplitInfoChip(prefix: 'Lv.', value: '$level'),
                    if (star is int && star > 0) _InfoChip(label: '$star 星', color: const Color(0xFFB07A12)),
                    if (reson != null) _InfoChip(label: '谐振 $reson'),
                  ],
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }
}

class _InfoChip extends StatelessWidget {
  const _InfoChip({required this.label, this.color = ink});
  final String label;
  final Color color;

  @override
  Widget build(BuildContext context) => Container(
    padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
    decoration: BoxDecoration(
      color: const Color(0xFFF0F4FB),
      borderRadius: BorderRadius.circular(8),
    ),
    child: Text(
      label,
      style: TextStyle(fontSize: 12, height: 1.25, fontWeight: FontWeight.w700, color: color),
    ),
  );
}

class _SplitInfoChip extends StatelessWidget {
  const _SplitInfoChip({required this.prefix, required this.value});
  final String prefix;
  final String value;

  @override
  Widget build(BuildContext context) => Container(
    padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
    decoration: BoxDecoration(
      color: const Color(0xFFF0F4FB),
      borderRadius: BorderRadius.circular(8),
    ),
    child: Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        Text(
          '$prefix ',
          style: const TextStyle(fontSize: 12, height: 1.25, fontWeight: FontWeight.w700, color: ink),
        ),
        Text(
          value,
          style: const TextStyle(fontSize: 12, height: 1.25, fontWeight: FontWeight.w700, color: ink),
        ),
      ],
    ),
  );
}

class _SkillsPanel extends StatelessWidget {
  const _SkillsPanel({required this.view});
  final RoleProfileView view;

  @override
  Widget build(BuildContext context) {
    return SurfaceCard(
      padding: const EdgeInsets.fromLTRB(16, 15, 16, 15),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          const _PanelTitle(icon: Icons.auto_awesome_rounded, title: '技能等级'),
          const SizedBox(height: 13),
          Wrap(
            spacing: 8,
            runSpacing: 12,
            alignment: WrapAlignment.start,
            children: [
              for (final item in view.skills)
                if (item['skill'] is Map)
                  _SkillTile(
                    skill: Map<String, dynamic>.from(item['skill'] as Map),
                    level: item['level'] is int ? item['level'] as int : null,
                  ),
            ],
          ),
        ],
      ),
    );
  }
}

class _SkillTile extends StatelessWidget {
  const _SkillTile({required this.skill, required this.level});
  final Map<String, dynamic> skill;
  final int? level;

  @override
  Widget build(BuildContext context) {
    final name = skill['name'] as String? ?? '';
    final type = skill['type'] as String? ?? '';
    final icon = profileImage(skill['iconUrl'], 'role_skill_icon');
    return SizedBox(
      width: 64,
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          Stack(
            clipBehavior: Clip.none,
            children: [
              GameArt(kind: ArtKind.skill, name: name, url: icon, size: 42),
              if (level != null)
                Positioned(
                  right: -4,
                  bottom: -4,
                  child: Container(
                    padding: const EdgeInsets.symmetric(horizontal: 5, vertical: 1),
                    decoration: BoxDecoration(
                      color: Colors.white,
                      borderRadius: BorderRadius.circular(7),
                      border: Border.all(color: brandBlue.withValues(alpha: .35)),
                    ),
                    child: Text(
                      'Lv.$level',
                      style: const TextStyle(fontSize: 9.5, fontWeight: FontWeight.w800, color: brandBlue),
                    ),
                  ),
                ),
            ],
          ),
          const SizedBox(height: 9),
          SkillTypeLabel(type.isEmpty ? null : type),
        ],
      ),
    );
  }
}

class _ChainsPanel extends StatelessWidget {
  const _ChainsPanel({required this.view});
  final RoleProfileView view;

  @override
  Widget build(BuildContext context) {
    final unlocked = view.chains.where((c) => c['unlocked'] == true).length;
    return SurfaceCard(
      padding: const EdgeInsets.fromLTRB(16, 15, 16, 15),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              const Expanded(
                child: _PanelTitle(icon: Icons.auto_awesome_outlined, title: '共鸣链'),
              ),
              Text(
                '$unlocked / ${view.chains.length} 已激活',
                style: const TextStyle(fontSize: 12, fontWeight: FontWeight.w700, color: brandBlue),
              ),
            ],
          ),
          const SizedBox(height: 12),
          Row(
            children: [
              for (final (index, chain) in view.chains.indexed)
                Expanded(
                  child: Padding(
                    padding: EdgeInsets.only(right: index == view.chains.length - 1 ? 0 : 4),
                    child: _ChainSlot(chain: chain),
                  ),
                ),
            ],
          ),
        ],
      ),
    );
  }
}

class _ChainSlot extends StatelessWidget {
  const _ChainSlot({required this.chain});
  final Map<String, dynamic> chain;

  @override
  Widget build(BuildContext context) {
    final unlocked = chain['unlocked'] == true;
    final order = chain['order'] ?? chain['num'] ?? '';
    final icon = profileImage(chain['iconUrl'], 'chain_icon');
    return Column(
      mainAxisSize: MainAxisSize.min,
      children: [
        Container(
          width: 40,
          height: 40,
          clipBehavior: Clip.antiAlias,
          padding: const EdgeInsets.all(4),
          decoration: BoxDecoration(
            shape: BoxShape.circle,
            color: unlocked ? const Color(0xFFEDF3FF) : const Color(0xFFF0F2F6),
            border: Border.all(
              color: unlocked ? brandBlue.withValues(alpha: .55) : const Color(0xFFD8DEE8),
              width: 1.3,
            ),
          ),
          child: Opacity(
            opacity: unlocked ? 1 : .35,
            child: icon == null
                ? Icon(Icons.star_rounded, size: 20, color: unlocked ? brandBlue : mutedInk)
                : Image.network(
                    icon,
                    key: ValueKey(icon),
                    fit: BoxFit.contain,
                    color: unlocked ? brandBlue : mutedInk,
                    colorBlendMode: BlendMode.srcIn,
                    excludeFromSemantics: true,
                    errorBuilder: (_, _, _) => Icon(Icons.star_rounded, size: 20, color: unlocked ? brandBlue : mutedInk),
                  ),
          ),
        ),
        const SizedBox(height: 5),
        Text(
          '$order',
          style: TextStyle(fontSize: 11, fontWeight: FontWeight.w700, color: unlocked ? brandBlue : mutedInk),
        ),
      ],
    );
  }
}

class _EchoGrid extends StatelessWidget {
  const _EchoGrid({required this.view});
  final RoleProfileView view;

  @override
  Widget build(BuildContext context) {
    final intro = [
      if (view.echoes.first['fetterDetail'] case final Map fetter)
        if (fetter['name'] is String) '${fetter['name']} × ${fetter['num'] ?? view.echoes.where((e) => e['fetterDetail']?['name'] == fetter['name']).length}',
    ];
    final avgCost = view.echoes.fold<int>(0, (sum, e) => sum + (e['cost'] is int ? e['cost'] as int : 0));
    final avgLevel = view.echoes.where((e) => e['level'] is int).fold<int>(0, (sum, e) => sum + (e['level'] as int));
    return SurfaceCard(
      padding: const EdgeInsets.fromLTRB(16, 15, 16, 15),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              const Expanded(child: _PanelTitle(icon: Icons.graphic_eq_rounded, title: '声骸配置')),
              if (view.echoes.isNotEmpty)
                Text(
                  'COST 共 $avgCost · 平均 Lv. ${(avgLevel / view.echoes.length).round()}',
                  style: const TextStyle(fontSize: 11, fontWeight: FontWeight.w700, color: mutedInk),
                ),
            ],
          ),
          if (intro.isNotEmpty) ...[
            const SizedBox(height: 8),
            Wrap(
              spacing: 6,
              runSpacing: 5,
              children: [for (final label in intro) _InfoChip(label: label, color: brandBlue)],
            ),
          ],
          const SizedBox(height: 12),
          LayoutBuilder(
            builder: (context, box) {
              final perRow = box.maxWidth < 280 ? 1 : 2;
              final width = (box.maxWidth - (perRow - 1) * 10) / perRow;
              return Wrap(
                spacing: 10,
                runSpacing: 10,
                children: [
                  for (final echo in view.echoes)
                    SizedBox(width: width, child: _EchoCard(echo: echo)),
                ],
              );
            },
          ),
        ],
      ),
    );
  }
}

class _EchoCard extends StatelessWidget {
  const _EchoCard({required this.echo});
  final Map<String, dynamic> echo;

  @override
  Widget build(BuildContext context) {
    final prop = echo['phantomProp'] is Map ? Map<String, dynamic>.from(echo['phantomProp'] as Map) : <String, dynamic>{};
    final fetter = echo['fetterDetail'] is Map ? Map<String, dynamic>.from(echo['fetterDetail'] as Map) : <String, dynamic>{};
    final name = prop['name'] as String? ?? '声骸';
    final icon = profileImage(prop['iconUrl'], 'phantom_icon');
    final setIcon = profileImage(fetter['iconUrl'], 'element_group_pic');
    final cost = echo['cost'] ?? prop['cost'];
    final level = echo['level'];
    final quality = echo['quality'] ?? prop['quality'];
    final mains = (echo['mainProps'] is List ? echo['mainProps'] as List : const []).whereType<Map>().toList();
    final subs = (echo['subProps'] is List ? echo['subProps'] as List : const []).whereType<Map>().toList();
    final validSubs = subs.where((s) => s['valid'] == true).length;
    return Container(
      padding: const EdgeInsets.all(11),
      decoration: BoxDecoration(
        color: const Color(0xFFF8FAFE),
        borderRadius: BorderRadius.circular(18),
        border: Border.all(color: const Color(0xFFE4EBF6)),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              GameArt(kind: ArtKind.echo, name: name, url: icon, size: 46),
              const SizedBox(width: 9),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      name,
                      maxLines: 2,
                      overflow: TextOverflow.ellipsis,
                      style: const TextStyle(fontSize: 13, height: 1.25, fontWeight: FontWeight.w800, color: ink),
                    ),
                    const SizedBox(height: 4),
                    Wrap(
                      spacing: 4,
                      runSpacing: 4,
                      crossAxisAlignment: WrapCrossAlignment.center,
                      children: [
                        if (cost != null) _InfoChip(label: 'COST $cost', color: brandBlue),
                        if (level != null) _InfoChip(label: 'Lv.$level'),
                        if (quality is int && quality > 0)
                          _InfoChip(label: '$quality 星', color: quality == 5 ? const Color(0xFFB07A12) : mutedInk),
                      ],
                    ),
                  ],
                ),
              ),
            ],
          ),
          if (fetter['name'] is String) ...[
            const SizedBox(height: 8),
            Row(
              children: [
                if (setIcon != null)
                  Image.network(
                    setIcon,
                    width: 16,
                    height: 16,
                    excludeFromSemantics: true,
                    errorBuilder: (_, _, _) => const Icon(Icons.layers_outlined, size: 14, color: mutedInk),
                  )
                else
                  const Icon(Icons.layers_outlined, size: 14, color: mutedInk),
                const SizedBox(width: 4),
                Expanded(
                  child: Text(
                    '${fetter['name']}${fetter['num'] != null ? ' × ${fetter['num']}' : ''}',
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: const TextStyle(fontSize: 11.5, fontWeight: FontWeight.w700, color: brandBlue),
                  ),
                ),
              ],
            ),
          ],
          const SizedBox(height: 8),
          const _EchoSubHeader(text: '主词条'),
          const SizedBox(height: 3),
          for (final main in mains)
            _PropLine(
              name: main['attributeName']?.toString() ?? '',
              value: main['attributeValue']?.toString() ?? '',
              iconUrl: profileImage(main['iconUrl'], 'phantom_attribute_icon_two'),
              emphasize: true,
            ),
          if (subs.isNotEmpty) ...[
            const SizedBox(height: 7),
            _EchoSubHeader(text: validSubs > 0 ? '副词条 · 有效 $validSubs/${subs.length}' : '副词条'),
            const SizedBox(height: 3),
            for (final sub in subs)
              _PropLine(
                name: sub['attributeName']?.toString() ?? '',
                value: sub['attributeValue']?.toString() ?? '',
                valid: sub['valid'] == true,
                hasValidity: sub['valid'] is bool,
              ),
          ],
        ],
      ),
    );
  }
}

class _EchoSubHeader extends StatelessWidget {
  const _EchoSubHeader({required this.text});
  final String text;

  @override
  Widget build(BuildContext context) => Text(
    text,
    style: const TextStyle(fontSize: 10.5, height: 1.2, fontWeight: FontWeight.w700, color: mutedInk),
  );
}

class _PropLine extends StatelessWidget {
  const _PropLine({
    required this.name,
    required this.value,
    this.iconUrl,
    this.emphasize = false,
    this.valid = true,
    this.hasValidity = false,
  });
  final String name;
  final String value;
  final String? iconUrl;
  final bool emphasize;
  final bool valid;
  final bool hasValidity;

  @override
  Widget build(BuildContext context) {
    final color = hasValidity && !valid ? const Color(0xFF98A4B6) : (emphasize ? ink : const Color(0xFF34445C));
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 1.5),
      child: Row(
        children: [
          if (iconUrl != null) ...[
            Image.network(
              iconUrl!,
              width: 13,
              height: 13,
              excludeFromSemantics: true,
              errorBuilder: (_, _, _) => const SizedBox.shrink(),
            ),
            const SizedBox(width: 4),
          ] else if (!emphasize) ...[
            Container(
              width: 4,
              height: 4,
              margin: const EdgeInsets.only(right: 4),
              decoration: BoxDecoration(
                shape: BoxShape.circle,
                color: hasValidity && !valid ? const Color(0xFFB9C2D0) : brandBlue.withValues(alpha: .65),
              ),
            ),
          ],
          Expanded(
            child: Text(
              name,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: TextStyle(fontSize: 11, height: 1.3, color: emphasize ? ink : mutedInk, fontWeight: emphasize ? FontWeight.w600 : FontWeight.w500),
            ),
          ),
          const SizedBox(width: 6),
          Text(
            value,
            style: TextStyle(
              fontSize: emphasize ? 12 : 11,
              height: 1.3,
              fontWeight: emphasize || (hasValidity && valid) ? FontWeight.w800 : FontWeight.w600,
              color: color,
            ),
          ),
        ],
      ),
    );
  }
}

class _AttributesPanel extends StatelessWidget {
  const _AttributesPanel({required this.view});
  final RoleProfileView view;

  @override
  Widget build(BuildContext context) {
    final items = view.attributes;
    return SurfaceCard(
      padding: const EdgeInsets.fromLTRB(16, 15, 16, 12),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              const Expanded(child: _PanelTitle(icon: Icons.tune_rounded, title: '属性面板')),
              Text(
                '${items.length} 项',
                style: const TextStyle(fontSize: 11, fontWeight: FontWeight.w700, color: mutedInk),
              ),
            ],
          ),
          const SizedBox(height: 10),
          LayoutBuilder(
            builder: (context, box) {
              final perRow = box.maxWidth < 280 ? 1 : 2;
              final width = (box.maxWidth - (perRow - 1) * 8) / perRow;
              return Wrap(
                spacing: 8,
                runSpacing: 8,
                children: [
                  for (final attr in items)
                    SizedBox(
                      width: width,
                      child: _AttributeTile(attr: attr),
                    ),
                ],
              );
            },
          ),
        ],
      ),
    );
  }
}

class _AttributeTile extends StatelessWidget {
  const _AttributeTile({required this.attr});
  final Map<String, dynamic> attr;

  @override
  Widget build(BuildContext context) {
    final name = attr['attributeName']?.toString() ?? '';
    final value = attr['attributeValue']?.toString() ?? '—';
    final icon = profileImage(attr['iconUrl'], 'role_attribute_icon');
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 9),
      decoration: BoxDecoration(
        color: const Color(0xFFF7F9FD),
        borderRadius: BorderRadius.circular(13),
        border: Border.all(color: const Color(0xFFEAF0F8)),
      ),
      child: Row(
        children: [
          if (icon != null)
            Image.network(
              icon,
              width: 20,
              height: 20,
              fit: BoxFit.contain,
              excludeFromSemantics: true,
              errorBuilder: (_, _, _) => const Icon(Icons.diamond_outlined, size: 16, color: Color(0xFFB4BFD0)),
            )
          else
            const Icon(Icons.diamond_outlined, size: 16, color: Color(0xFFB4BFD0)),
          const SizedBox(width: 7),
          Expanded(
            child: Text(
              name,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: const TextStyle(fontSize: 12, height: 1.3, color: mutedInk, fontWeight: FontWeight.w500),
            ),
          ),
          const SizedBox(width: 6),
          Text(
            value,
            style: const TextStyle(fontSize: 14, height: 1.3, fontWeight: FontWeight.w800, color: ink),
          ),
        ],
      ),
    );
  }
}

class _DetailFallback extends StatelessWidget {
  const _DetailFallback({required this.detailKeys});
  final Map<String, dynamic> detailKeys;

  @override
  Widget build(BuildContext context) => SurfaceCard(
    padding: const EdgeInsets.fromLTRB(16, 14, 16, 6),
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        const _PanelTitle(icon: Icons.receipt_long_outlined, title: '其他养成记录'),
        const SizedBox(height: 6),
        DataFields(value: detailKeys),
      ],
    ),
  );
}

class _PanelTitle extends StatelessWidget {
  const _PanelTitle({required this.icon, required this.title});
  final IconData icon;
  final String title;

  @override
  Widget build(BuildContext context) => Row(
    mainAxisSize: MainAxisSize.min,
    children: [
      Icon(icon, size: 17, color: brandBlue),
      const SizedBox(width: 6),
      Flexible(
        child: Text(
          title,
          maxLines: 1,
          overflow: TextOverflow.ellipsis,
          style: const TextStyle(fontSize: 15, fontWeight: FontWeight.w800, color: ink),
        ),
      ),
    ],
  );
}

int? _elementId(String? element) => switch (element) {
  '冷凝' => 1,
  '热熔' => 2,
  '导电' => 3,
  '气动' => 4,
  '衍射' => 5,
  '湮灭' => 6,
  _ => null,
};

Color _elementColor(int? id) => switch (id) {
  1 => const Color(0xFF5BB8F0),
  2 => const Color(0xFFF07A6A),
  3 => const Color(0xFFB56BE8),
  4 => const Color(0xFF4BC8A2),
  5 => const Color(0xFFD9B53E),
  6 => const Color(0xFFC652C9),
  _ => const Color(0xFF5388EE),
};

Color _elementText(int? id) => switch (id) {
  1 => const Color(0xFF1E6FA8),
  2 => const Color(0xFFB3463A),
  3 => const Color(0xFF7E3AB5),
  4 => const Color(0xFF1E8A6B),
  5 => const Color(0xFF8A6B08),
  6 => const Color(0xFF8D3392),
  _ => brandBlue,
};
