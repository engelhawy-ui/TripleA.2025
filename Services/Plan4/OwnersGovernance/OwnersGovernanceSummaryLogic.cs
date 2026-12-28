
namespace SimpleAccountingAppNew.Services.Plan4.OwnersGovernance
{
    /// <summary>
    /// تجميع لوحة حوكمة اتحاد ملاك واحد من سجلاته الممررة:
    /// اجتماعات قادمة وقرارات معلقة/معتمدة وصيانة مستحقة
    /// وأوامر شغل. تجميع فقط — كل قاعدة في منطقها الخاص،
    /// ولا رقم يظهر إلا مشتقًا من مدخل صريح.
    /// </summary>
    public static class OwnersGovernanceSummaryLogic
    {
        public static OwnersGovernanceDashboard BuildDashboard(
            int associationId,
            IReadOnlyList<OwnersMeeting> meetings,
            IReadOnlyList<OwnersResolution> resolutions,
            IReadOnlyList<PreventiveMaintenancePlan> maintenancePlans,
            IReadOnlyList<OwnersWorkOrder> workOrders,
            DateOnly asOf)
        {
            ArgumentNullException.ThrowIfNull(meetings);
            ArgumentNullException.ThrowIfNull(resolutions);
            ArgumentNullException.ThrowIfNull(maintenancePlans);
            ArgumentNullException.ThrowIfNull(workOrders);

            var ownMeetings = meetings
                .Where(m => m.AssociationId == associationId)
                .ToList();
            var upcoming = ownMeetings
                .Where(m => m.Status is OwnersMeetingStatus.Draft
                        or OwnersMeetingStatus.NoticeSent
                        or OwnersMeetingStatus.Postponed)
                .Where(m => DateOnly.FromDateTime(m.ScheduledAt) >= asOf)
                .OrderBy(m => m.ScheduledAt)
                .ThenBy(m => m.Id)
                .ToList();

            var ownMeetingIds = new HashSet<int>(
                ownMeetings.Select(m => m.Id));
            var ownResolutions = resolutions
                .Where(r => ownMeetingIds.Contains(r.MeetingId))
                .ToList();

            var dueMaintenance = PreventiveMaintenanceLogic.DueWorklist(
                maintenancePlans.Where(
                    p => p.AssociationId == associationId),
                asOf);

            var summary = OwnersWorkOrderLogic.Summarize(
                workOrders.Where(o => o.AssociationId == associationId),
                asOf.ToDateTime(TimeOnly.MaxValue));

            return new OwnersGovernanceDashboard(
                asOf,
                upcoming.Count,
                upcoming.FirstOrDefault(),
                ownResolutions.Count(r =>
                    r.Status is OwnersResolutionStatus.Draft
                        or OwnersResolutionStatus.Proposed
                        or OwnersResolutionStatus.Deferred),
                ownResolutions.Count(r =>
                    r.Status == OwnersResolutionStatus.Adopted),
                dueMaintenance,
                summary);
        }
    }
}
