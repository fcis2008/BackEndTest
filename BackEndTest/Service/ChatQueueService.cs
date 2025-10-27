using BackEndTest.Models;

namespace BackEndTest.Service
{
    public class ChatQueueService
    {
        private readonly Queue<ChatSession> _queue = new();
        private readonly List<ChatSession> _activeChats = new();
        private readonly List<Team> _teams = new();
        private readonly Team _overflowTeam;
        private readonly object _lock = new();

        private readonly TimeSpan _inactivityThreshold = TimeSpan.FromSeconds(3);

        public ChatQueueService()
        {
            // Define teams per spec
            _teams.Add(new Team
            {
                Name = "Team A",
                Agents =
            [
                new() { Name = "Lead", Level = SeniorityLevel.TeamLead },
                new() { Name = "Mid1", Level = SeniorityLevel.MidLevel },
                new() { Name = "Mid2", Level = SeniorityLevel.MidLevel },
                new() { Name = "Junior1", Level = SeniorityLevel.Junior }
            ]
            });

            _teams.Add(new Team
            {
                Name = "Team B",
                Agents = new List<Agent>
            {
                new() { Name = "Senior1", Level = SeniorityLevel.Senior },
                new() { Name = "Mid1", Level = SeniorityLevel.MidLevel },
                new() { Name = "Junior1", Level = SeniorityLevel.Junior },
                new() { Name = "Junior2", Level = SeniorityLevel.Junior }
            }
            });

            _teams.Add(new Team
            {
                Name = "Team C", // night shift
                Agents = new List<Agent>
            {
                new() { Name = "NightMid1", Level = SeniorityLevel.MidLevel },
                new() { Name = "NightMid2", Level = SeniorityLevel.MidLevel }
            }
            });

            _overflowTeam = new Team
            {
                Name = "Overflow",
                Agents = Enumerable.Range(1, 6)
                    .Select(i => new Agent { Name = $"Overflow{i}", Level = SeniorityLevel.Junior })
                    .ToList()
            };
        }

        #region Public API methods

        public string EnqueueChat(ChatSession session, bool isOfficeHours)
        {
            lock (_lock)
            {
                var activeTeam = GetActiveTeam();
                if (activeTeam == null)
                {
                    // Off hours and no active team
                    return "No active team on duty; chat refused.";
                }

                var capacity = (int)activeTeam.Capacity;
                var maxQueue = (int)Math.Floor(activeTeam.MaxQueueSize);

                // Current total queued + active for that team — but for simplicity we compare queue length
                if (_queue.Count >= maxQueue)
                {
                    // try overflow if office hours
                    if (isOfficeHours)
                    {
                        var overflowCapacity = (int)_overflowTeam.Capacity;
                        var overflowMaxQueue = (int)Math.Floor(_overflowTeam.MaxQueueSize);
                        // if overflow can accept at least one more chat (i.e., not full)
                        if (_queue.Count < maxQueue + overflowMaxQueue)
                        {
                            // assign via overflow attempt
                            var assigned = AssignChatToTeam(_overflowTeam, session);
                            if (assigned)
                                return $"Chat {session.Id} assigned to overflow.";
                            // if overflow couldn't assign immediately, enqueue to queue (if space)
                            if (_queue.Count < maxQueue + overflowMaxQueue)
                            {
                                _queue.Enqueue(session);
                                return $"Overflow busy — chat queued in overflow area.";
                            }
                        }

                        return "All queues (primary + overflow) full — chat refused.";
                    }

                    return "Queue full — chat refused.";
                }

                // There is room in primary queue; first attempt assignment immediately
                var assignedPrimary = AssignChatToTeam(activeTeam, session);
                if (assignedPrimary)
                    return $"Chat {session.Id} assigned immediately to active team ({activeTeam.Name}).";

                // If not assigned (all agents busy), enqueue
                _queue.Enqueue(session);
                return $"All agents busy — chat queued for team {activeTeam.Name}.";
            }
        }

        public bool UpdatePoll(Guid sessionId)
        {
            lock (_lock)
            {
                var s = _activeChats.FirstOrDefault(x => x.Id == sessionId);
                if (s != null)
                {
                    s.LastPollAt = DateTime.UtcNow;
                    return true;
                }

                // maybe still queued but polling - update its LastPollAt so monitor doesn't mark it inactive
                var inQueue = _queue.FirstOrDefault(q => q.Id == sessionId);
                if (inQueue != null)
                {
                    inQueue.LastPollAt = DateTime.UtcNow;
                    return true;
                }

                return false;
            }
        }

        /// <summary>
        /// Called by the background service every monitor tick (e.g., every 1s).
        /// - Marks chats inactive if they haven't polled within threshold.
        /// - Frees agent slots for any chats that become inactive.
        /// </summary>
        public void MonitorPollsAndCleanup()
        {
            lock (_lock)
            {
                var now = DateTime.UtcNow;
                var toRemove = new List<ChatSession>();

                foreach (var chat in _activeChats)
                {
                    if (!chat.IsActive) continue;

                    // If last poll older than threshold, mark inactive
                    if ((now - chat.LastPollAt) > _inactivityThreshold)
                    {
                        chat.IsActive = false;
                        toRemove.Add(chat);

                        // free agent slot if assigned
                        if (!string.IsNullOrEmpty(chat.AssignedAgent))
                        {
                            var agent = FindAgentByName(chat.AssignedAgent);
                            if (agent != null)
                            {
                                agent.CurrentChats = Math.Max(0, agent.CurrentChats - 1);
                                // Note: if shift ended already, AcceptNewChats might be false - we still free the slot
                            }
                        }
                    }
                }

                // remove inactive sessions from active list
                foreach (var r in toRemove)
                    _activeChats.Remove(r);
            }
        }

        /// <summary>
        /// Attempts to assign queued chats to available agents.
        /// Should be called periodically by the hosted service.
        /// </summary>
        public void TryAssignQueuedChats()
        {
            lock (_lock)
            {
                if (_queue.Count == 0) return;

                // We'll try to assign up to the current queue length items
                int initialQueueCount = _queue.Count;
                for (int i = 0; i < initialQueueCount; i++)
                {
                    if (_queue.Count == 0) break;

                    var session = _queue.Dequeue();
                    var activeTeam = GetActiveTeam();

                    bool assigned = false;

                    if (activeTeam != null)
                    {
                        // Try assign to active team first
                        assigned = AssignChatToTeam(activeTeam, session);
                    }

                    if (!assigned)
                    {
                        // If during office hours try overflow team
                        bool isOfficeHours = IsOfficeHours();
                        if (isOfficeHours)
                        {
                            assigned = AssignChatToTeam(_overflowTeam, session);
                        }
                    }

                    if (!assigned)
                    {
                        // Could not assign — put back to queue's tail
                        _queue.Enqueue(session);
                    }
                    // continue loop for next queue entry
                }
            }
        }

        #endregion

        #region Helper logic (assignment, lookup, shifts, teams)

        private bool AssignChatToTeam(Team team, ChatSession session)
        {
            // pick agents in order: prefer Junior -> MidLevel -> Senior -> TeamLead,
            // and within same seniority pick agent with least current chats,
            // skip agents that don't accept new chats (shift ended) or reached capacity.

            // create ordering map: Junior (0) ... TeamLead (3)
            var orderedAgents = team.Agents
                .Where(a => a.IsAcceptNewChats) // only those accepting new chats
                .OrderBy(a => SeniorityOrder(a.Level))   // junior first
                .ThenBy(a => a.CurrentChats)             // balance load
                .ToList();

            foreach (var agent in orderedAgents)
            {
                if (agent.CurrentChats < agent.MaxConcurrentChats)
                {
                    agent.CurrentChats++;
                    session.AssignedAgent = agent.Name;
                    session.IsActive = true;
                    session.LastPollAt = DateTime.UtcNow;
                    _activeChats.Add(session);
                    return true;
                }
            }

            // no agent available in this team
            return false;
        }

        private int SeniorityOrder(SeniorityLevel l) => l switch
        {
            SeniorityLevel.Junior => 0,
            SeniorityLevel.MidLevel => 1,
            SeniorityLevel.Senior => 2,
            SeniorityLevel.TeamLead => 3,
            _ => 4
        };

        private Agent? FindAgentByName(string agentName)
        {
            foreach (var t in _teams)
            {
                var a = t.Agents.FirstOrDefault(x => x.Name.Equals(agentName, StringComparison.OrdinalIgnoreCase));
                if (a != null) return a;
            }

            var overflowAgent = _overflowTeam.Agents.FirstOrDefault(x => x.Name.Equals(agentName, StringComparison.OrdinalIgnoreCase));
            if (overflowAgent != null) return overflowAgent;

            return null;
        }

        private Team? GetActiveTeam()
        {
            var hour = DateTime.UtcNow.Hour;

            if (hour >= 0 && hour < 8)
                return _teams.FirstOrDefault(t => t.Name == "Team C");
            if (hour >= 8 && hour < 16)
                return _teams.FirstOrDefault(t => t.Name == "Team A");
            if (hour >= 16 && hour < 24)
                return _teams.FirstOrDefault(t => t.Name == "Team B");

            return null;
        }

        private bool IsOfficeHours()
        {
            // Consider office hours when Team A or Team B are on duty (8:00 - 24:00)
            var hour = DateTime.UtcNow.Hour;
            return hour >= 8 && hour < 24;
        }

        #endregion
    }
}
