using System.Collections.Generic;
using Veyra.Content.Safety;
using Veyra.Core.Definitions;
using Veyra.Core.Validation;

namespace Veyra.Content.Catalog;

public static partial class ContentLoader
{
    internal sealed partial class Compiled
    {
        /// <summary>Cross-reference checks between kinds (VY1102) and the safety lint of blueprint addresses (VY1500).</summary>
        private void LinkRuntime(List<Diagnostic> diagnostics)
        {
            void Missing(string file, string what, string id) => diagnostics.Add(Diagnostic.Error(ContentDiagnosticCodes.ReferenceNotFound, $"{what} refers to unknown content '{id}'.", new DiagnosticLocation(File: file)));
            HashSet<string> misconfigurationIds = [];
            foreach (MisconfigurationKind kind in Misconfigurations)
            {
                misconfigurationIds.Add(kind.Id);
            }

            foreach (SensorPosture posture in SensorPostures.Values)
            {
                foreach (SensorDeployment deployment in posture.Deployments)
                {
                    foreach (string profile in deployment.Profiles)
                    {
                        if (!SensorProfiles.ContainsKey(profile))
                        {
                            Missing(posture.Id, "Sensor posture", profile);
                        }
                    }
                }
            }

            foreach (ActivityProfile activity in ActivityProfiles.Values)
            {
                foreach (KeyValuePair<string, string> text in activity.Text)
                {
                    if (text.Key.StartsWith("grammar:", System.StringComparison.Ordinal) && !Grammars.ContainsKey(text.Value))
                    {
                        Missing(activity.Id, "Activity profile", text.Value);
                    }
                }
            }

            foreach (EnvironmentBlueprint blueprint in Blueprints.Values)
            {
                string id = blueprint.Id;
                if (!TimeZones.ContainsKey(blueprint.TimeZoneId))
                {
                    Missing(id, "Blueprint time zone", blueprint.TimeZoneId);
                }

                if (!Holidays.ContainsKey(blueprint.HolidayCalendarId))
                {
                    Missing(id, "Blueprint holiday calendar", blueprint.HolidayCalendarId);
                }

                if (!PlatformProfiles.ContainsKey(blueprint.PlatformProfileId))
                {
                    Missing(id, "Blueprint platform", blueprint.PlatformProfileId);
                }

                List<string> osCatalogs = [blueprint.WorkstationOsCatalog];
                foreach (HostBlueprint server in blueprint.Servers)
                {
                    osCatalogs.Add(server.OsCatalog);
                }

                foreach (string catalog in osCatalogs)
                {
                    if (catalog.Length > 0 && !OsCatalogs.ContainsKey(catalog))
                    {
                        Missing(id, "Blueprint OS catalog", catalog);
                    }
                }

                foreach (string dataset in blueprint.Datasets.Values)
                {
                    if (!WeightedTables.ContainsKey(dataset))
                    {
                        Missing(id, "Blueprint dataset", dataset);
                    }
                }

                foreach (string behavior in new[] { blueprint.EmployeeBehaviorId, blueprint.RemoteWorkerBehaviorId, blueprint.ScannerBehaviorId, blueprint.SystemBehaviorId })
                {
                    if (!BehaviorProfiles.ContainsKey(behavior))
                    {
                        Missing(id, "Blueprint behavior", behavior);
                    }
                }

                if (!SensorPostures.ContainsKey(blueprint.DefaultPosture))
                {
                    Missing(id, "Blueprint default sensor posture", blueprint.DefaultPosture);
                }

                foreach (MisconfigurationSpec m in blueprint.Misconfigurations)
                {
                    if (!misconfigurationIds.Contains(m.Kind))
                    {
                        Missing(id, "Blueprint misconfiguration", m.Kind);
                    }
                }

                var addresses = new List<string>();
                foreach (HostBlueprint host in blueprint.Servers.AddRange(blueprint.NetworkDevices))
                {
                    addresses.Add(host.Address);
                }

                NetworkPlan n = blueprint.Network;
                foreach (string prefix in new[] { n.WorkstationPrefix, n.MobilePrefix, n.PublicFirewallPrefix, n.AdversaryPrefix, n.RemoteWorkerPrefix, n.ScannerPrefix, n.InternetPrefixA, n.InternetPrefixB })
                {
                    string padded = prefix;
                    while (padded.Split('.').Length < 4)
                    {
                        padded += "0.";
                    }

                    addresses.Add(padded + "1");
                }

                foreach (string address in addresses)
                {
                    if (!SafetyLint.IsReservedIpv4Address(address))
                    {
                        diagnostics.Add(Diagnostic.Error(ContentDiagnosticCodes.AddressNotSynthetic, $"The blueprint address {address} is outside the private and documentation ranges.", new DiagnosticLocation(File: id)));
                    }
                }
            }
        }
    }
}

