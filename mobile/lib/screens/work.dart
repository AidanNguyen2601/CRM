import 'package:flutter/material.dart';

import '../api.dart';
import '../theme.dart';
import '../ui.dart';

class WorkScreen extends StatelessWidget {
  const WorkScreen({super.key});

  static const scopes = {'today': 'Hôm nay', 'overdue': 'Quá hạn', 'upcoming': 'Kế hoạch', 'done': 'Đã xong'};

  @override
  Widget build(BuildContext context) => DefaultTabController(
        length: scopes.length,
        child: Scaffold(
          appBar: AppBar(title: const Text('Công việc'), bottom: TabBar(tabs: [for (final s in scopes.values) Tab(text: s)])),
          body: TabBarView(children: [
            for (final scope in scopes.keys)
              Loader<List<Map<String, dynamic>>>(
                load: () => api.list('mobile/v1/activities', {'scope': scope}),
                builder: (context, items, reload) => [
                  if (items.isEmpty) const Empty('Không có công việc.'),
                  for (final a in items) ActivityTile(a, reload: reload),
                ],
              ),
          ]),
        ),
      );
}

class ActivityTile extends StatelessWidget {
  const ActivityTile(this.activity, {super.key, required this.reload});
  final Map<String, dynamic> activity;
  final VoidCallback reload;

  @override
  Widget build(BuildContext context) {
    final a = activity;
    final planned = a['status'] == 'Planned';
    final overdue = planned && (DateTime.tryParse(a['dueDate'] as String)?.isBefore(DateTime.now()) ?? false);
    return RowCard(
      leading: IconBadge(activityIcons[a['type']] ?? Icons.event, const {'Call': green, 'Meeting': violet, 'Email': sky, 'Task': amber}[a['type']] ?? brand),
      title: a['subject'] as String,
      subtitle: a['related'] as String?,
      footer: Pill(date(a['dueDate'], time: true), overdue ? red : planned ? brand : green),
      trailing: planned && api.can('Activities.Edit')
          ? IconButton(
              icon: const Icon(Icons.check_circle_outline, color: green),
              tooltip: 'Hoàn thành',
              onPressed: () async {
                final result = await askText(context, 'Kết quả công việc');
                if (result == null || !context.mounted) return;
                if (await run(context, () => api.post('mobile/v1/activities/${a['id']}/complete', {'result': result}), 'Đã hoàn thành.')) reload();
              },
            )
          : null,
      onTap: () => showDialog<void>(
        context: context,
        builder: (c) => AlertDialog(
          title: Text(a['subject'] as String),
          content: Text((a['description'] as String?)?.isNotEmpty == true ? a['description'] as String : 'Không có ghi chú.'),
          actions: [TextButton(onPressed: () => Navigator.pop(c), child: const Text('Đóng'))],
        ),
      ),
    );
  }
}

/// Ghi cuộc gọi / cuộc gặp hoặc hẹn lịch cho khách hàng, lead, cơ hội.
class ActivityForm extends StatefulWidget {
  const ActivityForm({super.key, this.customerId, this.leadId, this.opportunityId, required this.relatedName});
  final int? customerId, leadId, opportunityId;
  final String relatedName;

  @override
  State<ActivityForm> createState() => _ActivityFormState();
}

class _ActivityFormState extends State<ActivityForm> {
  final subject = TextEditingController();
  final note = TextEditingController();
  String type = 'Call';
  bool done = true;
  DateTime due = DateTime.now();
  bool busy = false;

  Future<void> pickDue() async {
    final day = await showDatePicker(context: context, initialDate: due, firstDate: DateTime(due.year - 1), lastDate: DateTime(due.year + 2));
    if (day == null || !mounted) return;
    final time = await showTimePicker(context: context, initialTime: TimeOfDay.fromDateTime(due));
    if (time != null) setState(() => due = DateTime(day.year, day.month, day.day, time.hour, time.minute));
  }

  Future<void> save() async {
    if (subject.text.trim().isEmpty) {
      toast(context, 'Nhập tiêu đề.');
      return;
    }
    setState(() => busy = true);
    final ok = await run(
      context,
      () => api.post('mobile/v1/activities', {
        'type': type,
        'subject': subject.text.trim(),
        'description': note.text.trim(),
        'dueDate': (done ? DateTime.now() : due).toIso8601String(),
        'done': done,
        'customerId': widget.customerId,
        'leadId': widget.leadId,
        'opportunityId': widget.opportunityId,
      }),
      'Đã lưu hoạt động.',
    );
    if (!mounted) return;
    setState(() => busy = false);
    if (ok) Navigator.pop(context, true);
  }

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Ghi hoạt động')),
        body: ListView(padding: const EdgeInsets.all(16), children: [
          Text(widget.relatedName, style: Theme.of(context).textTheme.titleMedium),
          const SizedBox(height: 12),
          Wrap(spacing: 8, children: [
            for (final t in activityTypes.entries) ChoiceChip(label: Text(t.value), selected: type == t.key, onSelected: (_) => setState(() => type = t.key)),
          ]),
          SwitchListTile(contentPadding: EdgeInsets.zero, title: const Text('Đã thực hiện xong'), value: done, onChanged: (v) => setState(() => done = v)),
          if (!done) ListTile(contentPadding: EdgeInsets.zero, leading: const Icon(Icons.schedule), title: Text(date(due.toIso8601String(), time: true)), trailing: const Icon(Icons.edit), onTap: pickDue),
          TextField(controller: subject, maxLength: 200, decoration: const InputDecoration(labelText: 'Tiêu đề', border: OutlineInputBorder())),
          TextField(controller: note, minLines: 3, maxLines: 6, decoration: const InputDecoration(labelText: 'Nội dung / kết quả', border: OutlineInputBorder())),
          const SizedBox(height: 16),
          FilledButton(onPressed: busy ? null : save, child: const Text('Lưu')),
        ]),
      );
}

class NotificationsScreen extends StatelessWidget {
  const NotificationsScreen({super.key});

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Thông báo')),
        body: Loader<List<Map<String, dynamic>>>(
          load: () => api.list('mobile/v1/notifications'),
          builder: (context, items, reload) => [
            if (items.isEmpty) const Empty('Chưa có thông báo.'),
            if (items.any((n) => n['isRead'] != true))
              Align(
                alignment: Alignment.centerRight,
                child: TextButton(
                  onPressed: () async {
                    if (await run(context, () => api.post('mobile/v1/notifications/read'))) reload();
                  },
                  child: const Text('Đánh dấu đã đọc tất cả'),
                ),
              ),
            for (final n in items)
              RowCard(
                leading: IconBadge(Icons.notifications_rounded, n['isRead'] == true ? muted : brand),
                title: n['title'] as String,
                subtitle: [if (n['body'] != null) n['body'] as String, date(n['createdAt'], time: true)].join('\n'),
                trailing: n['isRead'] == true ? null : const Icon(Icons.circle, size: 10, color: brand),
                onTap: n['isRead'] == true
                    ? null
                    : () async {
                        if (await run(context, () => api.post('mobile/v1/notifications/read', null, {'id': '${n['id']}'}))) reload();
                      },
              ),
          ],
        ),
      );
}
