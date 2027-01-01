// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'companion_widgets.dart';

enum ArtKind { role, illustration, skill, weapon, echo, set }

class GameArt extends StatelessWidget {
  const GameArt({
    super.key,
    required this.kind,
    required this.name,
    required this.url,
    required this.size,
  });

  final ArtKind kind;
  final String name;
  final String? url;
  final double size;

  @override
  Widget build(BuildContext context) {
    final isSkill = kind == ArtKind.skill;
    final portrait = kind == ArtKind.illustration;
    final background = switch (kind) {
      ArtKind.skill => const Color(0xFF162C50),
      ArtKind.role => const Color(0xFFD6E4FF),
      ArtKind.illustration || ArtKind.set => Colors.transparent,
      _ => const Color(0xFFF0F4FB),
    };
    final fallback = Icon(
      switch (kind) {
        ArtKind.role || ArtKind.illustration => Icons.person_rounded,
        ArtKind.skill => Icons.bolt_rounded,
        ArtKind.weapon => Icons.gps_fixed_rounded,
        ArtKind.echo => Icons.graphic_eq_rounded,
        ArtKind.set => Icons.layers_outlined,
      },
      size: size * .54,
      color: isSkill ? Colors.white : brandBlue,
    );
    return Semantics(
      label: name,
      image: true,
      child: Container(
        width: size,
        height: portrait ? size * 1.38 : size,
        clipBehavior: Clip.antiAlias,
        padding: isSkill ? EdgeInsets.all(size * .07) : EdgeInsets.zero,
        decoration: BoxDecoration(
          color: background,
          borderRadius: BorderRadius.circular(size * (isSkill ? .5 : .25)),
        ),
        child: url == null
            ? fallback
            : Image.network(
                url!,
                key: ValueKey(url!),
                fit: BoxFit.contain,
                // The guide and player snapshot use opposite icon colors.
                // Preserve the alpha contour and use the same white glyph.
                color: isSkill ? Colors.white : null,
                colorBlendMode: isSkill ? BlendMode.srcIn : null,
                excludeFromSemantics: true,
                cacheWidth: (size * MediaQuery.devicePixelRatioOf(context))
                    .ceil()
                    .clamp(32, 384),
                frameBuilder: (context, image, frame, sync) => sync
                    ? image
                    : AnimatedOpacity(
                        opacity: frame == null ? 0 : 1,
                        duration: motionDuration(context, 140),
                        child: image,
                      ),
                errorBuilder: (_, _, _) => fallback,
              ),
      ),
    );
  }
}

class SkillTypeLabel extends StatelessWidget {
  const SkillTypeLabel(this.type, {super.key});
  final String? type;

  @override
  Widget build(BuildContext context) => Container(
    padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 3),
    decoration: BoxDecoration(
      color: const Color(0xFFE6EEFF),
      borderRadius: BorderRadius.circular(6),
    ),
    child: Text(
      type == null || type!.trim().isEmpty ? '类型未提供' : type!,
      textAlign: TextAlign.center,
      style: const TextStyle(
        fontSize: 12,
        height: 1.25,
        fontWeight: FontWeight.w700,
        color: Color(0xFF153F90),
      ),
    ),
  );
}

class NamedArt extends StatelessWidget {
  const NamedArt({
    super.key,
    required this.kind,
    required this.name,
    required this.url,
    this.size = 60,
    this.detail,
    this.skillType,
  });
  final ArtKind kind;
  final String name;
  final String? url;
  final double size;
  final String? detail;
  final String? skillType;

  @override
  Widget build(BuildContext context) => Column(
    mainAxisSize: MainAxisSize.min,
    children: [
      ExcludeSemantics(
        child: GameArt(kind: kind, name: name, url: url, size: size),
      ),
      const SizedBox(height: 6),
      if (kind == ArtKind.skill) ...[
        SkillTypeLabel(skillType),
        const SizedBox(height: 4),
      ],
      Text(
        name,
        textAlign: TextAlign.center,
        style: TextStyle(
          fontSize: kind == ArtKind.skill ? 14 : 13,
          fontWeight: kind == ArtKind.skill ? FontWeight.w700 : FontWeight.w600,
          color: ink,
          height: 1.32,
        ),
      ),
      if (detail != null)
        Text(
          detail!,
          textAlign: TextAlign.center,
          style: const TextStyle(
            fontSize: 13,
            fontWeight: FontWeight.w500,
            color: Color(0xFF394A63),
          ),
        ),
    ],
  );
}

class ArtGrid extends StatelessWidget {
  const ArtGrid({super.key, required this.items});
  final List<NamedArt> items;

  @override
  Widget build(BuildContext context) => LayoutBuilder(
    builder: (context, box) {
      final minWidth = MediaQuery.textScalerOf(context).scale(13) * 5.6;
      final limit = ((box.maxWidth + 8) / (minWidth + 8)).floor().clamp(
        1,
        items.length,
      );
      final rows = (items.length / limit).ceil();
      final columns = (items.length / rows).ceil();
      return Wrap(
        alignment: WrapAlignment.center,
        spacing: 8,
        runSpacing: 14,
        children: [
          for (final item in items)
            SizedBox(width: (box.maxWidth + 8) / columns - 8, child: item),
        ],
      );
    },
  );
}
