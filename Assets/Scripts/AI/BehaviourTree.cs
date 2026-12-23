// Scripts/AI/BehaviourTree.cs
//
// A small behaviour tree. Nothing in here knows about bots.
//
//   Selector   tries its children in order until one doesn't fail   ("or")
//   Sequence   runs its children in order until one doesn't succeed ("and")
//   Condition  a yes/no question
//   Act        does something; Running means "not finished, ask me again"
//
// The tree is REACTIVE: every tick starts again at the root. The order of a
// Selector's children is therefore their priority. A bot that is busy walking
// to a crop drops that the moment a branch further up (being shot at, say)
// starts to apply, without anybody having written a "crop → fight" transition.
// That is the point of using a tree instead of a state machine.
//
// Put a Condition in front of an Act instead of letting the Act itself fail: an
// Act counts as started the moment it is asked, so one that fails would restart
// the action after it on every tick.
//
// When a different action takes over, the old one's onExit runs, so an action
// can always clean up after itself.
using System;

namespace FarmOS.AI
{
    public enum BTStatus { Success, Failure, Running }

    public abstract class BTNode
    {
        public readonly string Name;
        protected BTNode(string name) => Name = name;
        internal abstract BTStatus Tick(BehaviourTree tree);
    }

    public sealed class Selector : BTNode
    {
        private readonly BTNode[] children;
        public Selector(string name, params BTNode[] children) : base(name) => this.children = children;

        internal override BTStatus Tick(BehaviourTree tree)
        {
            foreach (BTNode child in children)
            {
                BTStatus s = child.Tick(tree);
                if (s != BTStatus.Failure) return s;
            }
            return BTStatus.Failure;
        }
    }

    public sealed class Sequence : BTNode
    {
        private readonly BTNode[] children;
        public Sequence(string name, params BTNode[] children) : base(name) => this.children = children;

        internal override BTStatus Tick(BehaviourTree tree)
        {
            foreach (BTNode child in children)
            {
                BTStatus s = child.Tick(tree);
                if (s != BTStatus.Success) return s;
            }
            return BTStatus.Success;
        }
    }

    public sealed class Condition : BTNode
    {
        private readonly Func<bool> test;
        public Condition(string name, Func<bool> test) : base(name) => this.test = test;
        internal override BTStatus Tick(BehaviourTree tree) => test() ? BTStatus.Success : BTStatus.Failure;
    }

    public sealed class Act : BTNode
    {
        private readonly Func<BTStatus> tick;
        internal readonly Action OnEnter, OnExit;

        public Act(string name, Func<BTStatus> tick, Action onEnter = null, Action onExit = null) : base(name)
        {
            this.tick = tick;
            OnEnter = onEnter;
            OnExit = onExit;
        }

        internal override BTStatus Tick(BehaviourTree tree)
        {
            tree.Begin(this);
            return tick();
        }
    }

    public sealed class BehaviourTree
    {
        private readonly BTNode root;
        private Act current;
        private Act chosen;

        public BehaviourTree(BTNode root) => this.root = root;

        /// <summary>Name of the action the last tick settled on.</summary>
        public string Doing => current != null ? current.Name : "Nothing";

        public BTStatus Tick()
        {
            chosen = null;
            BTStatus s = root.Tick(this);
            if (chosen == null) Switch(null);       // no action applied at all
            return s;
        }

        internal void Begin(Act act)
        {
            chosen = act;
            Switch(act);
        }

        private void Switch(Act next)
        {
            if (next == current) return;
            Act old = current;
            current = next;
            old?.OnExit?.Invoke();
            next?.OnEnter?.Invoke();
        }
    }
}
