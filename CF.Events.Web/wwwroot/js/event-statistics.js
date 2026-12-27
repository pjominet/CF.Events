(function () {
    "use strict";

    const statisticsPanel = document.getElementById('collapseInviteeStatistics');
    const statisticsStorageKey = `activeInviteeStatisticsExpanded-${window.location.pathname}`;
    let statisticsLoaded = false;
    let statisticsPromise;
    let countsChart;
    let statusChart;
    let emailChart;
    let attendanceByDayChart;
    let costChart;
    const amountFormatter = new Intl.NumberFormat(undefined, {minimumFractionDigits: 2, maximumFractionDigits: 2});

    function formatAmount(amount) {
        return amountFormatter.format(Number(amount) || 0);
    }

    function calculatePercentages(counts) {
        const total = counts.reduce((sum, count) => sum + count, 0);
        if (total === 0) return [0, 0, 0];

        const exactPercentages = counts.map(count => count * 100 / total);
        const percentages = exactPercentages.map(Math.floor);
        const remainderOrder = exactPercentages
            .map((percentage, index) => ({index, remainder: percentage - percentages[index]}))
            .sort((left, right) => right.remainder - left.remainder);

        for (let i = 0; i < 100 - percentages.reduce((sum, percentage) => sum + percentage, 0); i++) {
            percentages[remainderOrder[i].index]++;
        }

        return percentages;
    }

    function renderInviteeStatistics(statistics) {
        const statusLabels = ['Pending', 'Attending', 'Declined'];
        const statusColors = ['#6c757d', '#198754', '#dc3545'];
        const groupColors = ['#9ba1a7', '#5eaa87', '#e77580'];
        const groups = statistics.groups;
        const people = statistics.people;
        const groupCounts = [groups.pending, groups.attending, groups.declined];
        const peopleCounts = [people.pending, people.attending, people.declined];
        const groupSegments = groupCounts.map((count, index) => Math.min(count, peopleCounts[index]));
        const additionalPeople = peopleCounts.map((count, index) => Math.max(count - groupSegments[index], 0));

        countsChart?.destroy();
        statusChart?.destroy();
        emailChart?.destroy();
        attendanceByDayChart?.destroy();
        costChart?.destroy();

        countsChart = new Chart(document.getElementById('inviteeCountsChart'), {
            type: 'bar',
            data: {
                labels: statusLabels,
                datasets: [{
                    label: 'Guest groups count',
                    data: groupSegments,
                    backgroundColor: groupColors
                }, {
                    label: 'Max. individual people',
                    data: additionalPeople,
                    backgroundColor: statusColors
                }]
            },
            options: {
                responsive: true,
                maintainAspectRatio: false,
                scales: {
                    x: {stacked: true},
                    y: {
                        stacked: true,
                        ticks: {precision: 0, stepSize: 10},
                        title: {display: true, text: 'People (groups included)'}
                    }
                },
                plugins: {
                    legend: {onClick: () => {}},
                    tooltip: {
                        callbacks: {
                            label: context => {
                                const index = context.dataIndex;
                                if (context.datasetIndex === 0) {
                                    const groupCount = groupCounts[index];
                                    const peopleCount = peopleCounts[index];
                                    const capNote = groupCount > peopleCount ? ` (shown as ${peopleCount}, capped to people count)` : '';
                                    return `Invitee groups: ${groupCount}; people: ${peopleCount}${capNote}`;
                                }

                                return `People: ${peopleCounts[index]} (${additionalPeople[index]} beyond groups)`;
                            }
                        }
                    }
                }
            }
        });

        const percentages = statistics.percentages;
        const percentageValues = [percentages.pending, percentages.attending, percentages.declined];
        statusChart = new Chart(document.getElementById('inviteeStatusChart'), {
            type: 'doughnut',
            data: {
                labels: statusLabels.map((label, index) => `${label} (${peopleCounts[index]}, ${percentageValues[index]}%)`),
                datasets: [{
                    data: [people.pending, people.attending, people.declined],
                    backgroundColor: statusColors
                }]
            },
            options: {
                responsive: true,
                maintainAspectRatio: false,
                plugins: {
                    legend: {position: 'bottom'},
                    tooltip: {
                        callbacks: {
                            label: context => `${statusLabels[context.dataIndex]} (${context.raw}, ${percentageValues[context.dataIndex]}%)`
                        }
                    }
                }
            }
        });

        const emailStatuses = statistics.emailStatuses;
        const emailLabels = ['Save-the-date sent', 'Invitations sent', 'No emails sent'];
        const emailCounts = [emailStatuses.saveDateSent, emailStatuses.invitesSent, emailStatuses.noEmailsSent];
        const emailPercentages = calculatePercentages(emailCounts);
        emailChart = new Chart(document.getElementById('inviteeEmailStatusChart'), {
            type: 'pie',
            data: {
                labels: emailLabels.map((label, index) => `${label} (${emailPercentages[index]}%)`),
                datasets: [{
                    data: emailCounts,
                    backgroundColor: ['#0d6efd', '#198754', '#adb5bd']
                }]
            },
            options: {
                responsive: true,
                maintainAspectRatio: false,
                plugins: {
                    legend: {position: 'bottom'},
                    tooltip: {
                        callbacks: {
                            label: context => `${emailLabels[context.dataIndex]}: ${context.raw} (${emailPercentages[context.dataIndex]}%)`
                        }
                    }
                }
            }
        });

        const attendanceByDay = statistics.attendanceByDay;
        const dayLabels = attendanceByDay.map(day => `Day ${day.day}`);
        const dayAttendees = attendanceByDay.map(day => day.attendees);
        attendanceByDayChart = new Chart(document.getElementById('inviteeAttendanceByDayChart'), {
            type: 'bar',
            data: {
                labels: dayLabels.map((label, index) => `${label} (${dayAttendees[index]})`),
                datasets: [{
                    data: dayAttendees,
                    backgroundColor: '#0d6efd'
                }]
            },
            options: {
                responsive: true,
                maintainAspectRatio: false,
                scales: {
                    y: {
                        beginAtZero: true,
                        ticks: {precision: 0, stepSize: 1}
                    }
                },
                plugins: {
                    legend: {display: false},
                    tooltip: {
                        callbacks: {
                            label: context => `${dayLabels[context.dataIndex]}: ${context.raw} people`
                        }
                    }
                }
            }
        });

        const costBreakdown = statistics.costBreakdown;
        const costStatistics = document.getElementById('inviteeCostStatistics');
        if (!costBreakdown) {
            costStatistics?.classList.add('d-none');
            return;
        }

        costStatistics?.classList.remove('d-none');
        const costSegments = [{
            label: `Price per head (${costBreakdown.attendingPeople} × ${formatAmount(costBreakdown.pricePerHead)})`,
            amount: costBreakdown.attendeeHeadCost,
            backgroundColor: '#198754'
        }, ...costBreakdown.additionalCosts.map((cost, index) => ({
            label: cost.label,
            amount: cost.amount,
            backgroundColor: ['#0d6efd', '#6f42c1', '#fd7e14', '#20c997', '#d63384', '#0dcaf0', '#ffc107', '#6c757d'][index % 8]
        }))];

        const totalCost = document.getElementById('inviteeTotalCost');
        if (totalCost) totalCost.textContent = `Total: ${formatAmount(costBreakdown.total)}`;

        costChart = new Chart(document.getElementById('inviteeCostChart'), {
            type: 'bar',
            data: {
                labels: ['Total event cost'],
                datasets: costSegments.map(segment => ({
                    label: segment.label,
                    data: [segment.amount],
                    backgroundColor: segment.backgroundColor,
                    stack: 'total-cost'
                }))
            },
            options: {
                indexAxis: 'y',
                responsive: true,
                maintainAspectRatio: false,
                scales: {
                    x: {
                        stacked: true,
                        beginAtZero: true,
                        ticks: {callback: value => formatAmount(value)}
                    },
                    y: {stacked: true}
                },
                plugins: {
                    legend: {position: 'bottom', onClick: () => {}},
                    tooltip: {
                        callbacks: {
                            label: context => `${context.dataset.label}: ${formatAmount(context.raw)}`
                        }
                    }
                }
            }
        });
    }

    async function loadInviteeStatistics() {
        if (statisticsLoaded || !statisticsPanel) return;
        if (statisticsPromise) return statisticsPromise;

        const errorElement = document.getElementById('inviteeStatisticsError');
        statisticsPromise = (async () => {
            try {
                const response = await fetch(statisticsPanel.dataset.statisticsUrl);
                if (!response.ok) throw new Error(`Request failed (${response.status})`);

                const statistics = await response.json();
                renderInviteeStatistics(statistics);
                statisticsLoaded = true;
                errorElement?.classList.add('d-none');
            } catch (error) {
                if (errorElement) {
                    errorElement.textContent = 'Unable to load invitee statistics. Please try opening this panel again.';
                    errorElement.classList.remove('d-none');
                }
                console.error('Error loading invitee statistics:', error);
            } finally {
                statisticsPromise = null;
            }
        })();

        return statisticsPromise;
    }

    if (statisticsPanel) {
        statisticsPanel.addEventListener('shown.bs.collapse', loadInviteeStatistics);
        statisticsPanel.addEventListener('shown.bs.collapse', function () {
            sessionStorage.setItem(statisticsStorageKey, 'true');
        });
        statisticsPanel.addEventListener('hidden.bs.collapse', function () {
            sessionStorage.removeItem(statisticsStorageKey);
        });

        if (sessionStorage.getItem(statisticsStorageKey) === 'true') {
            bootstrap.Collapse.getOrCreateInstance(statisticsPanel, {toggle: false}).show();
        }
    }
})();
