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
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        SingleChildScrollView(
          scrollDirection: Axis.horizontal,
          child: Row(
            children: [
              for (final game in state.games)
                Padding(
                  padding: const EdgeInsets.only(right: 8),
                  child: PressScale(
                    child: ChoiceChip(
                      label: Text(game['name'] as String),
                      selected: game['id'] == state.selectedGameId,
                      onSelected: state.chatting || state.busy
                          ? null
                          : (_) => state.selectGame(game['id'] as String),
                      showCheckmark: false,
                      padding: const EdgeInsets.symmetric(
                        horizontal: 14,
                        vertical: 13,
                      ),
                      backgroundColor: Colors.white,
                      selectedColor: const Color(0xFFE8EFFF),
                      side: BorderSide.none,
                      labelStyle: TextStyle(
                        color: game['id'] == state.selectedGameId
                            ? brandBlue
                            : mutedInk,
                        fontWeight: FontWeight.w600,
                        fontSize: 14,
                      ),
                      shape: RoundedRectangleBorder(
                        borderRadius: BorderRadius.circular(16),
                      ),
                    ),
                  ),
                ),
            ],
          ),
        ),
        if (state.accounts.isNotEmpty) ...[
          const SizedBox(height: 12),
          DropdownButtonFormField<String>(
            key: ValueKey('${state.selectedGameId}:${state.selectedAccountId}'),
            initialValue: state.selectedAccountId,
            isExpanded: true,
            isDense: false,
            itemHeight: null,
            hint: const Text('请选择要查看的账号'),
            decoration: const InputDecoration(
              prefixIcon: Icon(Icons.account_circle_outlined),
              labelText: '当前账号',
            ),
            style: const TextStyle(
              fontFamily: 'Roboto',
              fontSize: 16,
              color: ink,
            ),
            items: state.accounts
                .map(
                  (account) => DropdownMenuItem<String>(
                    value: account['key'] as String,
                    child: Text(
                      state.accountLabel(account),
                      maxLines: 2,
                      overflow: TextOverflow.ellipsis,
                    ),
                  ),
                )
                .toList(),
            onChanged: state.chatting || state.busy
                ? null
                : (value) {
                    if (value != null) state.selectAccount(value);
                  },
          ),
        ],
      ],
    );
  }
}
