namespace Fuse.Core.Models;

public enum TargetKind { Application, DataStore, External, MessageBroker }

public enum DependencyAuthKind { None, Account, Identity, ApiKey }

public enum DependencySeverity { Partial, Full }

// Zero keeps older snapshots and clients equivalent to a general dependency.
public enum DependencyInteraction { DependsOn, Calls, Reads, Writes, ReadsAndWrites, Publishes, Consumes }

public enum RiskTargetType { Application, ApplicationInstance, Dependency, DataStore, Account, ExternalResource }