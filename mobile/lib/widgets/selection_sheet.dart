// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'companion_widgets.dart';

/// One option shown in the app's shared bottom-sheet selector.
class SelectionOption<T> {
  const SelectionOption({
    required this.value,
    required this.title,
    this.subtitle,
    this.icon = Icons.circle_outlined,
  });
  final T value;
  final String title;
  final String? subtitle;
  final IconData icon;
}

/// Replaces native dropdowns and popup menus with a light card sheet that
/// matches [AccountSelector]'s picker and overview detail sheets.
Future<T?> showAppSelectionSheet<T>(
  BuildContext context, {
  required String title,
  required List<SelectionOption<T>> options,
  required T? selected,
  String? subtitle,
  String? footer,
  String keyPrefix = 'selection',
}) {
  return showModalBottomSheet<T>(
    context: context,
    isScrollControlled: true,
    useSafeArea: true,
    backgroundColor: pageBackground,
    showDragHandle: true,
    sheetAnimationStyle: AnimationStyle(
      duration: motionDuration(context),
      reverseDuration: motionDuration(context, 180),
    ),
    builder: (sheetContext) => _AppSelectionSheet<T>(
      title: title,
      subtitle: subtitle,
      options: options,
      selected: selected,
      footer: footer,
      keyPrefix: keyPrefix,
    ),
  );
}

class _AppSelectionSheet<T> extends StatelessWidget {
  const _AppSelectionSheet({
    required this.title,
    required this.subtitle,
    required this.options,
    required this.selected,
    required this.footer,
    required this.keyPrefix,
  });
  final String title;
  final String? subtitle;
  final List<SelectionOption<T>> options;
  final T? selected;
  final String? footer;
  final String keyPrefix;

  @override
  Widget build(BuildContext context) {
    return ConstrainedBox(
      constraints: BoxConstraints(
        maxHeight: MediaQuery.sizeOf(context).height * .82,
      ),
      child: ListView(
        shrinkWrap: true,
        padding: const EdgeInsets.fromLTRB(20, 2, 20, 24),
        children: [
          Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(title, style: Theme.of(context).textTheme.headlineMedium),
                    if (subtitle != null) ...[
                      const SizedBox(height: 4),
                      Text(subtitle!, style: Theme.of(context).textTheme.bodySmall),
                    ],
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
          const SizedBox(height: 14),
          for (final (index, option) in options.indexed) ...[
            _SelectionTile<T>(
              key: ValueKey('$keyPrefix-choice-$index'),
              option: option,
              selected: option.value == selected,
              onTap: () => Navigator.of(context).pop(option.value),
            ),
            const SizedBox(height: 10),
          ],
          if (footer != null) ...[
            const SizedBox(height: 6),
            Text(
              footer!,
              style: const TextStyle(fontSize: 12, height: 1.5, color: mutedInk),
            ),
          ],
        ],
      ),
    );
  }
}

class _SelectionTile<T> extends StatelessWidget {
  const _SelectionTile({
    super.key,
    required this.option,
    required this.selected,
    required this.onTap,
  });
  final SelectionOption<T> option;
  final bool selected;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final subtitle = option.subtitle;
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
              Container(
                width: 42,
                height: 42,
                alignment: Alignment.center,
                decoration: BoxDecoration(
                  shape: BoxShape.circle,
                  color: selected
                      ? const Color(0xFFD8E5FF)
                      : const Color(0xFFEAF0FF),
                ),
                child: Icon(
                  option.icon,
                  size: 21,
                  color: selected ? brandBlue : const Color(0xFF5E7AB5),
                ),
              ),
              const SizedBox(width: 13),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      option.title,
                      maxLines: 2,
                      overflow: TextOverflow.ellipsis,
                      style: const TextStyle(
                        fontSize: 15,
                        height: 1.3,
                        fontWeight: FontWeight.w700,
                        color: ink,
                      ),
                    ),
                    if (subtitle != null && subtitle.isNotEmpty) ...[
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
