// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import '../app_state.dart';
import '../services/game_images.dart';
import '../widgets/account_selector.dart';
import '../widgets/companion_widgets.dart';
import '../widgets/game_art.dart';
import 'guide_screen.dart';

class RolesScreen extends StatefulWidget {
  const RolesScreen({super.key, required this.state, required this.navigate});
  final AppState state;
  final ValueChanged<int> navigate;

  @override
  State<RolesScreen> createState() => _RolesScreenState();
}

class _RolesScreenState extends State<RolesScreen> {
  String query = '';

  @override
  Widget build(BuildContext context) {
    final state = widget.state;
    final roles = state.roles
        .where(
          (role) => (role['name'] as String).toLowerCase().contains(
            query.toLowerCase(),
          ),
        )
        .toList();
    return ListView(
      padding: const EdgeInsets.fromLTRB(20, 16, 20, 28),
      children: [
        Text('每位角色\n都有下一步', style: Theme.of(context).textTheme.headlineLarge),
        const SizedBox(height: 10),
        const Text('装备、技能与养成细节，都在这里'),
        const SizedBox(height: 24),
        if (state.snapshot == null)
          EmptyPanel(
            icon: Icons.people_outline_rounded,
            title: '先同步你的角色',
            description: '与桌面 McKuro 配对后，已有角色会出现在这里。',
            action: ActionButton(
              label: '连接桌面',
              icon: Icons.devices_rounded,
              onPressed: () => widget.navigate(3),
            ),
          )
        else ...[
          AccountSelector(state: state),
          const SizedBox(height: 18),
          TextField(
            style: const TextStyle(fontSize: 16),
            onChanged: (value) => setState(() => query = value),
            decoration: const InputDecoration(
              hintText: '搜索角色',
              prefixIcon: Icon(Icons.search_rounded),
            ),
          ),
          const SizedBox(height: 20),
          SectionHeading(
            title: '角色档案',
            caption:
                (state.selectedAccount?['roles'] as Map?)?['status'] ==
                    'available'
                ? '${roles.length} 位角色'
                : '尚未同步角色数据',
          ),
          if (state.needsAccount)
            const EmptyPanel(
              icon: Icons.switch_account_outlined,
              title: '请选择账号',
              description: '选定区服和 UID 后即可查看对应角色。',
            )
          else if (roles.isEmpty)
            EmptyPanel(
              icon: Icons.person_search_outlined,
              title: query.isEmpty ? '暂无角色记录' : '没有找到这个角色',
              description: query.isEmpty ? _emptyReason(state) : '换一个名字再试试',
            )
          else
            LayoutBuilder(
              builder: (context, constraints) => Wrap(
                spacing: 12,
                runSpacing: 12,
                children: roles
                    .map(
                      (role) => SizedBox(
                        width: (constraints.maxWidth - 12) / 2,
                        child: _RoleCard(
                          role: role,
                          onTap: () => Navigator.of(context).push(
                            PageRouteBuilder<void>(
                              transitionDuration: motionDuration(context),
                              reverseTransitionDuration: motionDuration(
                                context,
                                180,
                              ),
                              pageBuilder: (_, _, _) => RoleDetailScreen(
                                role: role,
                                isPunish: state.selectedGameId == 'punish',
                                onGuide: state.selectedGameId == 'waves'
                                    ? () => openWavesGuide(
                                        context,
                                        state,
                                        roleName:
                                            role['name'] == '漂泊者' &&
                                                role['element'] != null
                                            ? '漂泊者·${role['element']}'
                                            : role['name'] as String,
                                      )
                                    : null,
                                capturedAt:
                                    (state.selectedAccount?['roles']
                                        as Map?)?['capturedAt'],
                                sourceNote:
                                    (state.selectedAccount?['roles']
                                            as Map?)?['reason']
                                        as String?,
                              ),
                              transitionsBuilder: (_, animation, _, child) =>
                                  FadeTransition(
                                    opacity: animation,
                                    child: SlideTransition(
                                      position: Tween<Offset>(
                                        begin: const Offset(.06, 0),
                                        end: Offset.zero,
                                      ).animate(animation),
                                      child: child,
                                    ),
                                  ),
                            ),
                          ),
                        ),
                      ),
                    )
                    .toList(),
              ),
            ),
        ],
      ],
    );
  }

  String _emptyReason(AppState state) {
    final section = state.selectedAccount?['roles'];
    if (section is Map && section['reason'] is String) {
      return section['reason'] as String;
    }
    return '先在桌面端打开角色页面，再回到手机同步。';
  }
}

class _RoleCard extends StatelessWidget {
  const _RoleCard({required this.role, required this.onTap});
  final Map<String, dynamic> role;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) => SurfaceCard(
    onTap: onTap,
    padding: const EdgeInsets.all(17),
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Row(
          mainAxisAlignment: MainAxisAlignment.spaceBetween,
          children: [
            _RoleAvatar(role: role, size: 50),
            const Icon(
              Icons.north_east_rounded,
              size: 18,
              color: Color(0xFF9CA8BC),
            ),
          ],
        ),
        const SizedBox(height: 17),
        Text(
          role['name'] as String,
          maxLines: 2,
          overflow: TextOverflow.ellipsis,
          style: const TextStyle(
            fontSize: 16,
            fontWeight: FontWeight.w700,
            color: ink,
          ),
        ),
        const SizedBox(height: 6),
        Text(
          role['level'] == null ? '等级未提供' : 'Lv. ${role['level']}',
          style: const TextStyle(fontSize: 12, color: mutedInk),
        ),
        if (role['element'] != null) ...[
          const SizedBox(height: 12),
          Text(
            role['element'].toString(),
            style: const TextStyle(
              fontSize: 11,
              color: brandBlue,
              fontWeight: FontWeight.w600,
            ),
          ),
        ],
      ],
    ),
  );
}

class _RoleAvatar extends StatelessWidget {
  const _RoleAvatar({required this.role, required this.size});
  final Map<String, dynamic> role;
  final double size;

  @override
  Widget build(BuildContext context) {
    final url = role['iconUrl'];
    return ClipRRect(
      borderRadius: BorderRadius.circular(size * .32),
      child: Container(
        width: size,
        height: size,
        color: const Color(0xFFEAF0FF),
        child: url is String && Uri.tryParse(url)?.scheme == 'https'
            ? Image.network(
                url,
                fit: BoxFit.cover,
                errorBuilder: (_, _, _) => Icon(
                  Icons.person_rounded,
                  color: brandBlue,
                  size: size * .55,
                ),
              )
            : Icon(Icons.person_rounded, color: brandBlue, size: size * .55),
      ),
    );
  }
}

class RoleDetailScreen extends StatelessWidget {
  const RoleDetailScreen({
    super.key,
    required this.role,
    required this.isPunish,
    required this.capturedAt,
    this.sourceNote,
    this.onGuide,
  });
  final VoidCallback? onGuide;
  final Map<String, dynamic> role;
  final bool isPunish;
  final Object? capturedAt;
  final String? sourceNote;

  @override
  Widget build(BuildContext context) {
    final details = isPunish ? role['details'] as Map? : null;
    final frame = details?['body'] is Map ? details!['body'] as Map : details;
    final detailFields = Map<String, dynamic>.from(role)
      ..removeWhere(
        (key, _) =>
            ['name', 'iconUrl', 'level', 'element', 'rarity'].contains(key),
      );
    return Scaffold(
      appBar: AppBar(
        title: const Text(
          '角色档案',
          style: TextStyle(fontSize: 16, fontWeight: FontWeight.w600),
        ),
      ),
      body: ListView(
        padding: const EdgeInsets.fromLTRB(22, 8, 22, 32),
        children: [
          SurfaceCard(
            color: const Color(0xFFEAF0FF),
            child: Column(
              children: [
                const SizedBox(height: 8),
                _RoleAvatar(role: role, size: 88),
                const SizedBox(height: 19),
                Text(
                  role['name'] as String,
                  style: Theme.of(context).textTheme.headlineMedium,
                  textAlign: TextAlign.center,
                ),
                if (frame?['fightAbility'] case final int power) ...[
                  const SizedBox(height: 8),
                  Text(
                    '战力 $power',
                    style: const TextStyle(
                      fontSize: 20,
                      color: brandBlue,
                      fontWeight: FontWeight.w700,
                    ),
                  ),
                ],
                const SizedBox(height: 9),
                Wrap(
                  spacing: 12,
                  runSpacing: 8,
                  alignment: WrapAlignment.center,
                  children: [
                    if (frame?['grade'] case final String grade) Text(grade),
                    if (role['level'] != null) Text('Lv. ${role['level']}'),
                    if (role['element'] != null)
                      Text(role['element'].toString()),
                    if (role['rarity'] != null) Text('${role['rarity']} 星'),
                    if (frame?['career'] case final String career) Text(career),
                    if (frame?['effect'] case final String effect) Text(effect),
                  ],
                ),
                const SizedBox(height: 12),
                if (!isPunish && onGuide != null)
                  ActionButton(
                    label: '配队与养成攻略',
                    icon: Icons.menu_book_rounded,
                    onPressed: onGuide,
                  ),
              ],
            ),
          ),
          const SizedBox(height: 18),
          Text(
            '区块最近更新 ${displayTime(capturedAt)}',
            textAlign: TextAlign.center,
            style: Theme.of(context).textTheme.bodySmall,
          ),
          if (sourceNote != null) ...[
            const SizedBox(height: 8),
            Text(
              sourceNote!,
              textAlign: TextAlign.center,
              style: Theme.of(context).textTheme.bodySmall,
            ),
          ],
          const SizedBox(height: 24),
          if (isPunish) ...[
            SectionHeading(title: '机体配置', caption: '机体编号 ${role['id']}'),
            _PunishEquipment(details: details, weapon: role['weapon'] as Map?),
          ] else ...[
            _WavesPictures(role: role),
            const SectionHeading(title: '养成明细', caption: '缺失项目需先在桌面端加载角色详情'),
            SurfaceCard(child: DataFields(value: detailFields)),
          ],
        ],
      ),
    );
  }
}

class _WavesPictures extends StatelessWidget {
  const _WavesPictures({required this.role});
  final Map<String, dynamic> role;

  @override
  Widget build(BuildContext context) {
    final weapon = role['weapon'];
    final echoes = <NamedArt>[];
    final skills = <NamedArt>[];
    if (role['echoes'] case final List list) {
      for (final item in list) {
        if (item case {'phantomProp': {'name': final String name}}) {
          echoes.add(
            NamedArt(
              kind: ArtKind.echo,
              name: name,
              url: profileImage(item['phantomProp']['iconUrl'], 'phantom_icon'),
              detail: item['level'] == null ? null : 'Lv. ${item['level']}',
            ),
          );
        }
      }
    }
    if (role['skills'] case final List list) {
      for (final item in list) {
        if (item case {'skill': {'name': final String name}}) {
          skills.add(
            NamedArt(
              kind: ArtKind.skill,
              name: name,
              size: 56,
              skillType: item['skill']['type'] as String?,
              url: profileImage(item['skill']['iconUrl'], 'role_skill_icon'),
              detail: item['level'] == null ? null : 'Lv. ${item['level']}',
            ),
          );
        }
      }
    }
    if (weapon?['weapon']?['weaponName'] == null &&
        echoes.isEmpty &&
        skills.isEmpty) {
      return const SizedBox.shrink();
    }
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        const SectionHeading(title: '当前装备与技能'),
        SurfaceCard(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              if (weapon case {
                'weapon': {'weaponName': final String name},
              }) ...[
                Row(
                  children: [
                    GameArt(
                      kind: ArtKind.weapon,
                      name: name,
                      size: 64,
                      url: profileImage(
                        weapon['weapon']['weaponIcon'],
                        'weapon_icon',
                      ),
                    ),
                    const SizedBox(width: 14),
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            name,
                            style: Theme.of(context).textTheme.titleMedium,
                          ),
                          Text(
                            [
                              '武器',
                              if (weapon['level'] != null)
                                'Lv. ${weapon['level']}',
                              if (weapon['resonLevel'] != null)
                                '谐振 ${weapon['resonLevel']}',
                            ].join(' · '),
                          ),
                        ],
                      ),
                    ),
                  ],
                ),
              ],
              for (final (label, items) in [('声骸', echoes), ('技能', skills)])
                if (items.isNotEmpty) ...[
                  const Divider(height: 26),
                  Text(label, style: Theme.of(context).textTheme.titleMedium),
                  const SizedBox(height: 14),
                  ArtGrid(items: items),
                ],
            ],
          ),
        ),
        const SizedBox(height: 16),
      ],
    );
  }
}

class _PunishEquipment extends StatelessWidget {
  const _PunishEquipment({required this.details, required this.weapon});

  final Map? details;
  final Map? weapon;

  @override
  Widget build(BuildContext context) {
    final info = weapon ?? details?['weaponInfo'] as Map?;
    final partner = details?['partner'] as Map?;
    final sections = <String, List<String>>{
      '武器': [
        if (info?['weapon'] case {'name': final String name}) name,
        if (info?['overRunLevel'] case final int level) '谐振等级 $level',
      ],
      '武器共鸣': [
        if (info?['resonanceList'] case final List skills)
          for (final skill in skills)
            if (skill case {'name': final String name}) name,
      ],
      '意识套装': [
        if (details?['chipSuitList'] case final List suits)
          for (final suit in suits)
            if (suit case {'name': final String name})
              suit['num'] == null ? name : '$name × ${suit['num']}',
      ],
      '辅助机': [
        if (partner?['partner'] case {'name': final String name}) name,
        if (partner?['grade'] case final String grade) grade,
        if (partner?['level'] case final int level) 'Lv. $level',
      ],
    }..removeWhere((_, items) => items.isEmpty);
    if (sections.isEmpty) {
      return const SurfaceCard(child: Text('暂无装备明细。请在桌面端打开这台机体的详情后重新同步。'));
    }
    return SurfaceCard(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          for (final section in sections.entries) ...[
            if (section.key != sections.keys.first)
              const Divider(height: 32, color: Color(0xFFE4EAF4)),
            Text(section.key, style: Theme.of(context).textTheme.titleSmall),
            const SizedBox(height: 10),
            Wrap(
              spacing: 8,
              runSpacing: 8,
              children: [
                for (final value in section.value)
                  DecoratedBox(
                    decoration: BoxDecoration(
                      color: const Color(0xFFEDF3FF),
                      borderRadius: BorderRadius.circular(12),
                    ),
                    child: Padding(
                      padding: const EdgeInsets.symmetric(
                        horizontal: 12,
                        vertical: 9,
                      ),
                      child: Text(
                        value,
                        style: const TextStyle(
                          color: ink,
                          fontSize: 15,
                          fontWeight: FontWeight.w600,
                        ),
                      ),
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
