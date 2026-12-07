import 'package:flutter/material.dart';

import '../api.dart';
import '../theme.dart';
import '../ui.dart';

Widget ticketPills(Map<String, dynamic> t) => Wrap(spacing: 6, runSpacing: 4, children: [
      Pill(t['statusLabel'] as String, const {'New': sky, 'InProgress': brand, 'WaitingCustomer': amber, 'Resolved': green, 'Closed': muted}[t['status']] ?? muted),
      Pill(t['priorityLabel'] as String, const {'Low': muted, 'Normal': sky, 'High': amber, 'Urgent': red}[t['priority']] ?? muted),
    ]);

class TicketsScreen extends StatefulWidget {
  const TicketsScreen({super.key});

  @override
  State<TicketsScreen> createState() => _TicketsScreenState();
}

class _TicketsScreenState extends State<TicketsScreen> {
  static const scopes = {'open': 'Đang mở', 'mine': 'Của tôi', 'all': 'Tất cả'};
  int version = 0;

  @override
  Widget build(BuildContext context) => DefaultTabController(
        length: scopes.length,
        child: Scaffold(
          appBar: AppBar(title: const Text('Phiếu hỗ trợ'), bottom: TabBar(tabs: [for (final s in scopes.values) Tab(text: s)])),
          body: TabBarView(children: [
            for (final scope in scopes.keys)
              Loader<List<Map<String, dynamic>>>(
                key: ValueKey('$scope$version'),
                load: () => api.list('mobile/v1/tickets', {'scope': scope}),
                builder: (context, items, reload) => [
                  if (items.isEmpty) const Empty('Không có phiếu.'),
                  for (final t in items)
                    RowCard(
                      leading: IconBadge(t['overdue'] == true ? Icons.warning_amber_rounded : Icons.confirmation_number_outlined, t['overdue'] == true ? red : brand),
                      title: t['subject'] as String,
                      subtitle: '${t['number']} · ${t['customer'] ?? ''}\nHạn ${date(t['resolveDueAt'], time: true)}',
                      footer: ticketPills(t),
                      onTap: () async {
                        await Navigator.push(context, MaterialPageRoute(builder: (_) => TicketScreen(t['id'] as int)));
                        reload();
                      },
                    ),
                ],
              ),
          ]),
          floatingActionButton: api.can('Tickets.Create')
              ? FloatingActionButton.extended(
                  icon: const Icon(Icons.add),
                  label: const Text('Phiếu mới'),
                  onPressed: () async {
                    final saved = await Navigator.push<bool>(context, MaterialPageRoute(builder: (_) => const TicketForm()));
                    if (saved == true) setState(() => version++);
                  },
                )
              : null,
        ),
      );
}

class TicketScreen extends StatefulWidget {
  const TicketScreen(this.id, {super.key});
  final int id;

  @override
  State<TicketScreen> createState() => _TicketScreenState();
}

class _TicketScreenState extends State<TicketScreen> {
  final reply = TextEditingController();
  bool internal = false;
  int version = 0;

  Future<void> act(String action) async {
    String? resolution;
    if (action == 'resolve') {
      resolution = await askText(context, 'Cách giải quyết', required: true);
      if (resolution == null || !mounted) return;
    }
    if (await run(context, () => api.post('mobile/v1/tickets/${widget.id}/action', {'action': action, 'resolution': resolution}), 'Đã cập nhật.')) {
      setState(() => version++);
    }
  }

  Future<void> send() async {
    final body = reply.text.trim();
    if (body.isEmpty) return;
    if (await run(context, () => api.post('mobile/v1/tickets/${widget.id}/comments', {'body': body, 'isInternal': internal}), 'Đã lưu trao đổi.')) {
      reply.clear();
      setState(() => version++);
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Chi tiết phiếu')),
        body: Loader<Map<String, dynamic>>(
          key: ValueKey(version),
          load: () => api.get('mobile/v1/tickets/${widget.id}'),
          builder: (context, d, reload) {
            final t = d['ticket'] as Map<String, dynamic>;
            final open = d['isOpen'] == true;
            final canEdit = api.can('Tickets.Edit');
            return [
              AppCard(
                child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                  Text(t['subject'] as String, style: const TextStyle(fontSize: 18, fontWeight: FontWeight.w700, color: ink)),
                  const SizedBox(height: 4),
                  Text('${t['number']} · ${t['customer'] ?? ''}\nHạn ${date(t['resolveDueAt'], time: true)}', style: const TextStyle(color: muted)),
                  const SizedBox(height: 8),
                  ticketPills(t),
                  if (d['description'] != null) Padding(padding: const EdgeInsets.only(top: 10), child: Text(d['description'] as String)),
                ]),
              ),
              if (d['resolution'] != null) RowCard(leading: const IconBadge(Icons.check_circle, green), title: 'Cách giải quyết', subtitle: d['resolution'] as String),
              if (open && canEdit)
                Padding(
                  padding: const EdgeInsets.all(12),
                  child: Wrap(spacing: 8, children: [
                    OutlinedButton(onPressed: () => act('take'), child: const Text('Nhận xử lý')),
                    if (t['status'] == 'WaitingCustomer')
                      OutlinedButton(onPressed: () => act('progress'), child: const Text('Tiếp tục xử lý'))
                    else
                      OutlinedButton(onPressed: () => act('waiting'), child: const Text('Chờ khách')),
                    FilledButton(onPressed: () => act('resolve'), child: const Text('Đã giải quyết')),
                  ]),
                ),
              const Section('Trao đổi'),
              for (final c in (d['comments'] as List).cast<Map<String, dynamic>>())
                RowCard(
                  leading: IconBadge(
                    c['isSystem'] == true ? Icons.info_outline : c['isInternal'] == true ? Icons.lock_outline : Icons.chat_bubble_outline,
                    c['isSystem'] == true ? muted : c['isInternal'] == true ? amber : brand,
                    size: 34,
                  ),
                  title: c['body'] as String,
                  subtitle: [c['author'] as String?, date(c['createdAt'], time: true), if (c['isInternal'] == true && c['isSystem'] != true) 'nội bộ'].whereType<String>().join(' · '),
                ),
              if (canEdit)
                Padding(
                  padding: const EdgeInsets.all(12),
                  child: Column(children: [
                    TextField(controller: reply, minLines: 2, maxLines: 5, decoration: const InputDecoration(labelText: 'Nội dung trao đổi', border: OutlineInputBorder())),
                    Row(children: [
                      Checkbox(value: internal, onChanged: (v) => setState(() => internal = v ?? false)),
                      const Expanded(child: Text('Ghi chú nội bộ')),
                      FilledButton.icon(onPressed: send, icon: const Icon(Icons.send), label: const Text('Lưu')),
                    ]),
                  ]),
                ),
            ];
          },
        ),
      );
}

class TicketForm extends StatefulWidget {
  const TicketForm({super.key});

  @override
  State<TicketForm> createState() => _TicketFormState();
}

class _TicketFormState extends State<TicketForm> {
  final subject = TextEditingController();
  final description = TextEditingController();
  Map<String, dynamic>? customer;
  String priority = 'Normal';
  bool busy = false;

  static const priorities = {'Low': 'Thấp', 'Normal': 'Trung bình', 'High': 'Cao', 'Urgent': 'Khẩn cấp'};

  Future<void> save() async {
    if (customer == null || subject.text.trim().isEmpty) {
      toast(context, 'Chọn khách hàng và nhập tiêu đề.');
      return;
    }
    setState(() => busy = true);
    final ok = await run(
      context,
      () => api.post('mobile/v1/tickets', {
        'customerId': customer!['id'],
        'subject': subject.text.trim(),
        'description': description.text.trim(),
        'priority': priority,
      }),
      'Đã tạo phiếu.',
    );
    if (!mounted) return;
    setState(() => busy = false);
    if (ok) Navigator.pop(context, true);
  }

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Phiếu mới')),
        body: ListView(padding: const EdgeInsets.all(16), children: [
          Autocomplete<Map<String, dynamic>>(
            displayStringForOption: (c) => c['name'] as String,
            optionsBuilder: (value) async {
              if (value.text.trim().length < 2) return const [];
              try {
                return await api.list('mobile/v1/ticket-customers', {'q': value.text.trim()});
              } on ApiException {
                return const [];
              }
            },
            onSelected: (c) => customer = c,
            fieldViewBuilder: (context, controller, focus, submit) => TextField(
              controller: controller,
              focusNode: focus,
              onChanged: (_) => customer = null,
              decoration: const InputDecoration(labelText: 'Khách hàng (gõ để tìm) *', border: OutlineInputBorder()),
            ),
          ),
          const SizedBox(height: 12),
          TextField(controller: subject, maxLength: 200, decoration: const InputDecoration(labelText: 'Tiêu đề *', border: OutlineInputBorder())),
          TextField(controller: description, minLines: 3, maxLines: 6, decoration: const InputDecoration(labelText: 'Mô tả', border: OutlineInputBorder())),
          const SizedBox(height: 12),
          Wrap(spacing: 8, children: [
            for (final p in priorities.entries) ChoiceChip(label: Text(p.value), selected: priority == p.key, onSelected: (_) => setState(() => priority = p.key)),
          ]),
          const SizedBox(height: 16),
          FilledButton(onPressed: busy ? null : save, child: const Text('Lưu')),
        ]),
      );
}
